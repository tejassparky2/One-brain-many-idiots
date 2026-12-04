using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace OneBrain.Game.Rooms
{
    /// <summary>
    /// Room registry plus the fixed 50 Hz loop that ticks every room on one thread. Transport-agnostic:
    /// the web host feeds it connections and text frames.
    /// </summary>
    public sealed class GameServer : IDisposable
    {
        private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ"; // no I or O
        private const int EmptyRoomTicks = 60 * GameRoom.TickRate;
        public const int MaxRooms = 500;

        private readonly ConcurrentDictionary<string, GameRoom> _rooms = new ConcurrentDictionary<string, GameRoom>();
        private readonly ConcurrentDictionary<int, GameRoom> _roomOf = new ConcurrentDictionary<int, GameRoom>();
        private readonly Random _random;
        private readonly object _randomLock = new object();
        private Thread _thread;
        private volatile bool _running;

        /// <summary>Forces every new room to a match length (used for demos and automated end-to-end runs).</summary>
        public MatchLength? ForcedLength;
        public long TicksRun { get; private set; }
        public int RoomCount => _rooms.Count;

        public GameServer(int seed = 0) { _random = seed == 0 ? new Random() : new Random(seed); }

        public GameRoom FindRoom(string code) => code != null && _rooms.TryGetValue(code.Trim().ToUpperInvariant(), out var r) ? r : null;

        public void OnMessage(IClientConnection conn, string text)
        {
            if (text == null || text.Length > 4096) return;
            string type = null, code = null;
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
                type = Protocol.Str(doc.RootElement, "t");
                code = Protocol.Str(doc.RootElement, "code");
            }
            catch (JsonException) { return; }

            GameRoom room;
            if (type == "create")
            {
                room = CreateRoom();
                if (room == null) { conn.Send("{\"t\":\"err\",\"text\":\"The server is full right now.\"}"); return; }
                SwitchRoom(conn, room);
            }
            else if (type == "join" || type == "resume")
            {
                room = FindRoom(code);
                if (room == null) { conn.Send(type == "resume" ? "{\"t\":\"err\",\"text\":\"resume_failed\"}" : "{\"t\":\"err\",\"text\":\"No room with that code.\"}"); return; }
                SwitchRoom(conn, room);
            }
            else if (!_roomOf.TryGetValue(conn.ConnectionId, out room)) return;

            room.Receive(conn, text);
        }

        private void SwitchRoom(IClientConnection conn, GameRoom room)
        {
            if (_roomOf.TryGetValue(conn.ConnectionId, out var old) && old != room) old.Disconnected(conn);
            _roomOf[conn.ConnectionId] = room;
        }

        public void OnDisconnected(IClientConnection conn)
        {
            if (_roomOf.TryRemove(conn.ConnectionId, out var room)) room.Disconnected(conn);
        }

        public GameRoom CreateRoom()
        {
            if (_rooms.Count >= MaxRooms) return null;
            for (int attempt = 0; attempt < 100; attempt++)
            {
                string code;
                int seed;
                lock (_randomLock)
                {
                    code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[_random.Next(CodeAlphabet.Length)]).ToArray());
                    seed = _random.Next();
                }
                var room = new GameRoom(code, seed);
                if (ForcedLength.HasValue) room.Length = ForcedLength.Value;
                if (_rooms.TryAdd(code, room)) return room;
            }
            return null;
        }

        /// <summary>One loop step: tick every room, drop rooms nobody has been in for a minute.</summary>
        public void TickAll()
        {
            TicksRun++;
            foreach (var room in _rooms.Values)
            {
                room.Tick();
                if (room.EmptyTicks > EmptyRoomTicks) _rooms.TryRemove(room.Code, out _);
            }
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "OneBrain loop" };
            _thread.Start();
        }

        private void Loop()
        {
            var sw = Stopwatch.StartNew();
            double step = 1000.0 / GameRoom.TickRate;
            double next = sw.Elapsed.TotalMilliseconds;
            while (_running)
            {
                double now = sw.Elapsed.TotalMilliseconds;
                if (now < next)
                {
                    int wait = (int)(next - now);
                    if (wait > 1) Thread.Sleep(wait - 1); else Thread.Yield();
                    continue;
                }
                try { TickAll(); }
                catch (Exception ex) { Console.Error.WriteLine("[loop] " + ex); }
                next += step;
                if (sw.Elapsed.TotalMilliseconds - next > 250) next = sw.Elapsed.TotalMilliseconds; // fell far behind: skip, don't spiral
            }
        }

        public void Dispose()
        {
            _running = false;
            _thread?.Join(1000);
        }
    }
}
