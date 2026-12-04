using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using OneBrain.Core;
using OneBrain.Game.Sim;

namespace OneBrain.Game.Rooms
{
    /// <summary>
    /// One party: lobby seats, the running match, the kitchen simulation and fan-out of
    /// per-recipient messages. All state is touched only on the loop thread: transports
    /// <see cref="Post"/> work into the inbox and <see cref="Tick"/> drains it.
    ///
    /// Hidden information leaves the server only through <see cref="Protocol.Event"/> (filtered
    /// by audience) and the per-recipient parts of snapshots (<c>my</c>, <c>sab</c>, <c>rec</c>).
    /// </summary>
    public sealed class GameRoom
    {
        public const int MaxSeats = 6;
        public const int TickRate = 50;
        private const int LobbySeatGraceTicks = 15 * TickRate;
        private const int MaxBookmarksPerPlayer = 5;
        private static readonly string[] BotNames = { "Bot Bernard", "Bot Ladle", "Bot Crouton", "Bot Gristle", "Bot Noodle", "Bot Clatter" };

        private sealed class Watcher
        {
            public IClientConnection Connection;
            public string Name;
        }

        public readonly string Code;
        private readonly ConcurrentQueue<Action> _inbox = new ConcurrentQueue<Action>();
        private readonly List<Seat> _seats = new List<Seat>();
        private readonly List<Watcher> _watchers = new List<Watcher>();
        private readonly RoleHistory _history = new RoleHistory();
        private readonly Random _random;
        private readonly Func<string> _newToken;
        private int _nextPlayerId;
        private PlayerId _host = PlayerId.None;
        private bool _lobbyDirty = true;

        // settings (host only)
        public MatchLength Length = MatchLength.Standard;
        public bool BotsCanSabotage = true;
        public bool ChaosEnabled = true;

        // running match
        private MatchController _match;
        private KitchenWorld _world;
        private bool _worldIsLive;
        private MatchStats _stats;
        private readonly Dictionary<PlayerId, BotBrain> _bots = new Dictionary<PlayerId, BotBrain>();
        private readonly Dictionary<PlayerId, Dictionary<BodyChannel, InputPacket>> _pendingInput = new Dictionary<PlayerId, Dictionary<BodyChannel, InputPacket>>();
        private readonly List<object[]> _fx = new List<object[]>();
        private int _logCursor;
        private ulong _matchSeed;
        private int _matchesPlayed;

        public int RoomTick { get; private set; }
        public int EmptyTicks { get; private set; }
        public bool InMatch => _match != null;
        public MatchController Match => _match;
        public KitchenWorld World => _world;
        public int SeatCount => _seats.Count;
        public int ConnectedHumans => _seats.Count(s => !s.IsBot && s.Connection != null) + _watchers.Count;
        public IReadOnlyList<Seat> Seats => _seats;

        public GameRoom(string code, int seed, Func<string> tokenFactory = null)
        {
            Code = code;
            _random = new Random(seed);
            _newToken = tokenFactory ?? (() => Guid.NewGuid().ToString("N"));
        }

        public void Post(Action work) => _inbox.Enqueue(work);

        // ============================================================== transport entry points

        /// <summary>Called on any thread. The message is parsed here and handled on the loop thread.</summary>
        public void Receive(IClientConnection conn, string text)
        {
            JsonElement msg;
            try
            {
                using (var doc = JsonDocument.Parse(text)) msg = doc.RootElement.Clone();
            }
            catch (JsonException) { return; }
            if (msg.ValueKind != JsonValueKind.Object) return;
            Post(() => Handle(conn, msg));
        }

        public void Disconnected(IClientConnection conn) => Post(() => Detach(conn));

        // ============================================================== loop

        public void Tick()
        {
            RoomTick++;
            while (_inbox.TryDequeue(out var work))
            {
                try { work(); }
                catch (Exception ex) { Console.Error.WriteLine("[room " + Code + "] " + ex); }
            }

            if (_match != null) TickMatch();
            else TickLobby();

            if (_lobbyDirty) { _lobbyDirty = false; BroadcastLobby(); }
            EmptyTicks = ConnectedHumans == 0 ? EmptyTicks + 1 : 0;
        }

        private void TickLobby()
        {
            for (int i = _seats.Count - 1; i >= 0; i--)
            {
                var s = _seats[i];
                if (!s.IsBot && s.Connection == null && s.DisconnectedAtTick >= 0 && RoomTick - s.DisconnectedAtTick > LobbySeatGraceTicks)
                {
                    _seats.RemoveAt(i);
                    _lobbyDirty = true;
                }
            }
            FixHost();
            if (RoomTick % TickRate == 0) RefillTokens();
        }

        private void RefillTokens()
        {
            foreach (var s in _seats)
            {
                s.ChatTokens = Math.Min(5, s.ChatTokens + 1);
                s.PingTokens = Math.Min(3, s.PingTokens + 1);
            }
        }

        private void TickMatch()
        {
            var m = _match;
            if (RoomTick % TickRate == 0) RefillTokens();

            // 1. Inputs that arrived since the last tick: latest per channel, Action is sticky.
            foreach (var kv in _pendingInput)
                foreach (var p in kv.Value.Values) m.SubmitInput(p);
            _pendingInput.Clear();

            // 2. Bots.
            foreach (var kv in _bots)
                if (m.Players.TryGet(kv.Key, out var bot)) kv.Value.Act(bot, m, _world);

            // 3. Rules.
            var before = m.Phase;
            m.Tick();

            // 4. World lifecycle: a practice world during warm-up, a fresh one when the mission starts.
            if (m.Phase == MatchPhase.Warmup && _world == null)
            {
                _world = new KitchenWorld(new MatchBridge(m), _matchSeed ^ 0x5eed) { ChaosEnabled = false };
            }
            if (m.Phase == MatchPhase.Gameplay && !_worldIsLive)
            {
                _world = new KitchenWorld(new MatchBridge(m), _matchSeed) { ChaosEnabled = ChaosEnabled };
                _worldIsLive = true;
                _fx.Clear();
            }

            // 5. Physics.
            if (m.IsSimulationRunning && _world != null)
            {
                var drives = new ChannelDrive[BodyChannels.Count];
                foreach (var ch in BodyChannels.All)
                {
                    var eff = m.Router.GetEffective(ch);
                    bool human = eff.Source == ControlSource.Owner || eff.Source == ControlSource.Pilot || eff.Source == ControlSource.Hijacker;
                    drives[(int)ch] = new ChannelDrive { Human = human, Idle = eff.Idle, Input = eff.Input };
                }
                _world.Step(1f / TickRate, drives);
                foreach (var e in _world.Events)
                {
                    if (_worldIsLive) _stats.Record(e, m.Router, m.ActiveTick / (float)TickRate, m.Config.MissionDurationSeconds);
                    _fx.Add(Fx(e));
                }
                _world.Events.Clear();
            }

            // 6. Rule events, filtered per recipient.
            FlushEvents();

            // 7. Snapshots: 25 Hz while the body moves, 5 Hz otherwise.
            int every = m.IsSimulationRunning ? 2 : 10;
            if (RoomTick % every == 0 || m.Phase != before) SendSnapshots();

            // 8. End of match.
            if (m.Phase == MatchPhase.Results) FinishMatch();
        }

        // ============================================================== message handling

        private Seat SeatOf(IClientConnection c) => _seats.FirstOrDefault(s => s.Connection == c);
        private Watcher WatcherOf(IClientConnection c) => _watchers.FirstOrDefault(w => w.Connection == c);

        private void Handle(IClientConnection conn, JsonElement msg)
        {
            string t = Protocol.Str(msg, "t");
            switch (t)
            {
                case "create":
                case "join": Join(conn, Protocol.CleanName(Protocol.Str(msg, "name"))); return;
                case "resume": Resume(conn, Protocol.Str(msg, "token")); return;
            }

            var seat = SeatOf(conn);
            if (seat == null)
            {
                var w = WatcherOf(conn);
                if (w != null && t == "chat") Chat(null, w.Name, Protocol.Str(msg, "text"), spectator: true);
                return;
            }

            switch (t)
            {
                case "ready": if (_match == null) { seat.Ready = Protocol.Bool(msg, "on"); _lobbyDirty = true; } break;
                case "profile":
                    if (_match == null)
                    {
                        if (msg.TryGetProperty("name", out _)) seat.Name = Protocol.CleanName(Protocol.Str(msg, "name"));
                        if (msg.TryGetProperty("color", out _)) seat.Color = Math.Clamp(Protocol.Int(msg, "color"), 0, 11);
                        _lobbyDirty = true;
                    }
                    break;
                case "settings": if (seat.Id == _host && _match == null) ApplySettings(msg); break;
                case "addBot": if (seat.Id == _host && _match == null) AddBot(); break;
                case "removeBot": if (seat.Id == _host && _match == null) RemoveBot(Protocol.Int(msg, "p", -1)); break;
                case "kick": if (seat.Id == _host && _match == null) Kick(Protocol.Int(msg, "p", -1)); break;
                case "start": if (seat.Id == _host && _match == null) StartMatch(conn); break;
                case "loaded": _match?.ReportClientLoaded(seat.Id); break;
                case "in": QueueInput(seat, msg); break;
                case "hijack":
                    if (_match != null)
                    {
                        var r = _match.RequestHijack(seat.Id, (BodyChannel)Math.Clamp(Protocol.Int(msg, "c"), 0, BodyChannels.Count - 1));
                        Send(conn, new Dictionary<string, object> { ["t"] = "hijackResult", ["r"] = r.ToString() });
                    }
                    break;
                case "vote":
                    if (_match != null)
                    {
                        int target = Protocol.Int(msg, "p", -1);
                        var r = _match.SubmitVote(seat.Id, target < 0 ? VoteChoice.Skip : VoteChoice.Against(new PlayerId(target)));
                        Send(conn, new Dictionary<string, object> { ["t"] = "voteResult", ["r"] = r.ToString() });
                    }
                    break;
                case "pilot":
                    if (_match != null)
                    {
                        var r = _match.RequestPilot(seat.Id, (BodyChannel)Math.Clamp(Protocol.Int(msg, "c"), 0, BodyChannels.Count - 1));
                        Send(conn, new Dictionary<string, object> { ["t"] = "pilotResult", ["r"] = r.ToString() });
                    }
                    break;
                case "unpilot": _match?.ReleasePilot(seat.Id); break;
                case "chat": Chat(seat, seat.Name, Protocol.Str(msg, "text"), IsSpectator(seat)); break;
                case "emote": Emote(seat, Protocol.Str(msg, "e")); break;
                case "ping": Ping(seat, msg); break;
                case "bookmark": Bookmark(seat); break;
                case "predict": Predict(seat, Protocol.Int(msg, "p", -1)); break;
            }
        }

        private void Join(IClientConnection conn, string name)
        {
            Detach(conn, quiet: true);
            if (_match != null)
            {
                _watchers.Add(new Watcher { Connection = conn, Name = name });
                Send(conn, new Dictionary<string, object> { ["t"] = "joined", ["code"] = Code, ["you"] = -1, ["spectator"] = true });
                SendMatchIntro(conn, PlayerId.None, spectator: true);
                return;
            }
            if (_seats.Count >= MaxSeats)
            {
                var bot = _seats.LastOrDefault(s => s.IsBot);
                if (bot == null) { Error(conn, "That room is full (6 players)."); return; }
                _seats.Remove(bot);
            }
            var seat = new Seat(new PlayerId(_nextPlayerId++), name, false, _newToken()) { Connection = conn, Color = FreeColor() };
            _seats.Add(seat);
            if (!_host.IsValid || !_seats.Any(s => s.Id == _host)) _host = seat.Id;
            Send(conn, new Dictionary<string, object> { ["t"] = "joined", ["code"] = Code, ["you"] = seat.Id.Value, ["token"] = seat.Token, ["spectator"] = false });
            _lobbyDirty = true;
        }

        private void Resume(IClientConnection conn, string token)
        {
            var seat = token == null ? null : _seats.FirstOrDefault(s => !s.IsBot && s.Token == token);
            if (seat == null) { Error(conn, "resume_failed"); return; }
            Detach(conn, quiet: true);
            var old = seat.Connection;
            seat.Connection = conn;
            seat.DisconnectedAtTick = -1;
            if (old != null && old != conn) old.Close();
            Send(conn, new Dictionary<string, object> { ["t"] = "joined", ["code"] = Code, ["you"] = seat.Id.Value, ["token"] = seat.Token, ["spectator"] = false });
            if (_match != null)
            {
                if (old == null) _match.OnPlayerReconnected(seat.Id);
                _pendingInput.Remove(seat.Id);
                SendMatchIntro(conn, seat.Id, IsSpectator(seat));
            }
            _lobbyDirty = true;
        }

        private void Detach(IClientConnection conn) => Detach(conn, quiet: false);

        private void Detach(IClientConnection conn, bool quiet)
        {
            var w = WatcherOf(conn);
            if (w != null) _watchers.Remove(w);
            var seat = SeatOf(conn);
            if (seat == null) return;
            seat.Connection = null;
            seat.DisconnectedAtTick = RoomTick;
            if (_match != null) _match.OnPlayerDisconnected(seat.Id);
            _lobbyDirty = true;
            FixHost();
        }

        private void FixHost()
        {
            var host = _seats.FirstOrDefault(s => s.Id == _host);
            if (host != null && host.Connection != null) return;
            var next = _seats.FirstOrDefault(s => !s.IsBot && s.Connection != null);
            if (next != null && next.Id != _host) { _host = next.Id; _lobbyDirty = true; }
            else if (next == null && host == null) _host = PlayerId.None;
        }

        private int FreeColor()
        {
            for (int c = 0; c < 12; c++) if (!_seats.Any(s => s.Color == c)) return c;
            return 0;
        }

        private void ApplySettings(JsonElement msg)
        {
            if (msg.TryGetProperty("length", out _)) Length = (MatchLength)Math.Clamp(Protocol.Int(msg, "length"), 0, 2);
            if (msg.TryGetProperty("botsSab", out _)) BotsCanSabotage = Protocol.Bool(msg, "botsSab");
            if (msg.TryGetProperty("chaos", out _)) ChaosEnabled = Protocol.Bool(msg, "chaos");
            _lobbyDirty = true;
        }

        private void AddBot()
        {
            if (_seats.Count >= MaxSeats) return;
            int n = _seats.Count(s => s.IsBot);
            var bot = new Seat(new PlayerId(_nextPlayerId++), BotNames[n % BotNames.Length], true, _newToken()) { Color = FreeColor(), Ready = true };
            _seats.Add(bot);
            _lobbyDirty = true;
        }

        private void RemoveBot(int id)
        {
            var bot = id >= 0 ? _seats.FirstOrDefault(s => s.IsBot && s.Id.Value == id) : _seats.LastOrDefault(s => s.IsBot);
            if (bot != null) { _seats.Remove(bot); _lobbyDirty = true; }
        }

        private void Kick(int id)
        {
            var s = _seats.FirstOrDefault(x => x.Id.Value == id && x.Id != _host);
            if (s == null) return;
            if (s.IsBot) { RemoveBot(id); return; }
            _seats.Remove(s);
            if (s.Connection != null)
            {
                Error(s.Connection, "You were removed from the room by the host.");
                s.Connection.Close();
            }
            _lobbyDirty = true;
        }

        // ============================================================== starting / finishing

        public string CanStart()
        {
            if (_seats.Count < RoleAssignmentService.MinPlayers) return "Need at least 4 players (add bots to fill seats).";
            if (_seats.Count > MaxSeats) return "At most 6 players.";
            if (_seats.Any(s => !s.IsBot && s.Connection == null)) return "Waiting for a disconnected player.";
            if (_seats.Any(s => !s.IsBot && !s.Ready && s.Id != _host)) return "Everyone must be ready.";
            return null;
        }

        private void StartMatch(IClientConnection hostConn)
        {
            var why = CanStart();
            if (why != null) { Error(hostConn, why); return; }

            _matchSeed = (ulong)_random.Next() << 20 ^ (ulong)_random.Next();
            var slots = _seats.Select(s => new PlayerSlot(s.Id, s.Name, s.IsBot)).ToList();
            _match = new MatchController(Presets.For(Length), KitchenCatastrophe.Create(), slots, _matchSeed, _history)
            {
                BotsMayBeSaboteur = BotsCanSabotage,
            };
            _world = null;
            _worldIsLive = false;
            _stats = new MatchStats();
            _logCursor = 0;
            _fx.Clear();
            _pendingInput.Clear();
            _bots.Clear();
            foreach (var s in _seats)
            {
                s.Bookmarks = 0;
                s.Sequence = 0;
                if (s.IsBot) _bots[s.Id] = new BotBrain(_matchSeed + (ulong)s.Id.Value * 7919UL);
            }
            foreach (var s in _seats.Where(s => s.Connection != null)) SendMatchIntro(s.Connection, s.Id, false);
            foreach (var w in _watchers) SendMatchIntro(w.Connection, PlayerId.None, true);
            _lobbyDirty = true;
        }

        private void FinishMatch()
        {
            var m = _match;
            FlushEvents();
            var r = m.Result;
            var predictions = new List<object>();
            foreach (var kv in _stats.Predictions)
                predictions.Add(new Dictionary<string, object> { ["p"] = kv.Key.Value, ["guess"] = int.Parse(kv.Value), ["right"] = r != null && r.Saboteur.Value.ToString() == kv.Value });
            var msg = new Dictionary<string, object>
            {
                ["t"] = "results",
                ["result"] = r == null ? null : Protocol.Result(r),
                ["players"] = PlayerList(m),
                ["awards"] = _stats.Awards(m),
                ["highlights"] = _stats.TopHighlights(6),
                ["bookmarks"] = _stats.Bookmarks.Select(MatchStats.ToDict).ToArray(),
                ["predictions"] = predictions,
            };
            string json = Protocol.Serialize(msg);
            foreach (var s in _seats) s.Connection?.Send(json);
            foreach (var w in _watchers) w.Connection.Send(json);

            _match = null;
            _world = null;
            _worldIsLive = false;
            _bots.Clear();
            _matchesPlayed++;

            // Back to the lobby: departed players lose their seat, spectators who joined mid-match get one if there is room.
            _seats.RemoveAll(s => !s.IsBot && s.Connection == null);
            foreach (var s in _seats) if (!s.IsBot) s.Ready = false;
            foreach (var w in _watchers.ToList())
            {
                if (_seats.Count >= MaxSeats) break;
                _watchers.Remove(w);
                var seat = new Seat(new PlayerId(_nextPlayerId++), w.Name, false, _newToken()) { Connection = w.Connection, Color = FreeColor() };
                _seats.Add(seat);
                Send(w.Connection, new Dictionary<string, object> { ["t"] = "joined", ["code"] = Code, ["you"] = seat.Id.Value, ["token"] = seat.Token, ["spectator"] = false, ["keepScreen"] = true });
            }
            FixHost();
            _lobbyDirty = true;
        }

        private List<Dictionary<string, object>> PlayerList(MatchController m)
        {
            return m.Players.All.Select(p =>
            {
                var seat = _seats.FirstOrDefault(s => s.Id == p.Id);
                return new Dictionary<string, object>
                {
                    ["id"] = p.Id.Value, ["name"] = p.DisplayName, ["bot"] = p.IsBot, ["color"] = seat?.Color ?? 0,
                    // Roles are revealed only once the match is over.
                    ["role"] = m.Phase == MatchPhase.Results ? p.ServerRole.ToString() : null,
                };
            }).ToList();
        }

        /// <summary>Static match data plus a replay of every event this recipient may see (for late joiners and reconnects).</summary>
        private void SendMatchIntro(IClientConnection conn, PlayerId you, bool spectator)
        {
            var m = _match;
            var cfg = m.Config;
            var intro = new Dictionary<string, object>
            {
                ["t"] = "match",
                ["you"] = you.Value,
                ["spectator"] = spectator,
                ["players"] = PlayerList(m),
                ["tasks"] = m.Map.Tasks.Select(d => new Dictionary<string, object>
                {
                    ["id"] = d.Id, ["desc"] = d.Description, ["steps"] = d.Steps, ["req"] = d.Required,
                    ["gate"] = d.RequiresMeetingSlotsPassed, ["pre"] = d.Prerequisites,
                }).ToArray(),
                ["config"] = new Dictionary<string, object>
                {
                    ["tickRate"] = cfg.TickRate, ["mission"] = cfg.MissionDurationSeconds, ["meetings"] = cfg.MeetingTimesSeconds,
                    ["discussion"] = cfg.DiscussionSeconds, ["voting"] = cfg.VotingSeconds, ["hijack"] = cfg.HijackDurationSeconds,
                    ["cooldown"] = cfg.HijackCooldownSeconds, ["maxCharges"] = cfg.MaxHijackCharges, ["warmup"] = cfg.WarmupSeconds,
                    ["reveal"] = cfg.RoleRevealSeconds, ["grace"] = cfg.ReconnectGraceSeconds,
                },
                ["layout"] = LayoutJson(),
            };
            Send(conn, intro);
            bool spec = spectator;
            foreach (var e in m.Log.All)
            {
                if (!EventLog.IsVisibleTo(e, you, spec)) continue;
                var d = Protocol.Event(e, cfg.TickRate);
                if (d == null) continue;
                d["replay"] = true;
                Send(conn, d);
            }
        }

        private static Dictionary<string, object> LayoutJson()
        {
            object P(Vec2 v) => new[] { Protocol.R(v.X), Protocol.R(v.Y) };
            return new Dictionary<string, object>
            {
                ["w"] = KitchenLayout.Width, ["d"] = KitchenLayout.Depth, ["counterH"] = KitchenLayout.CounterHeight,
                ["counters"] = KitchenLayout.Counters.Select(c => new object[] { c.Name, Protocol.R(c.Area.MinX), Protocol.R(c.Area.MinY), Protocol.R(c.Area.MaxX), Protocol.R(c.Area.MaxY) }).ToArray(),
                ["stations"] = new Dictionary<string, object>
                {
                    ["pantry"] = P(KitchenLayout.PantryCrate), ["prepBowl"] = P(KitchenLayout.PrepBowlHome), ["knife"] = P(KitchenLayout.KnifeHome),
                    ["board"] = P(KitchenLayout.ChoppingBoard), ["stove"] = P(KitchenLayout.Stove), ["dial"] = P(KitchenLayout.StoveDial),
                    ["ladle"] = P(KitchenLayout.LadleHome), ["recipe"] = P(KitchenLayout.RecipeCard), ["shelf"] = P(KitchenLayout.BowlShelf),
                    ["sink"] = P(KitchenLayout.SinkBasin), ["sponge"] = P(KitchenLayout.SpongeHome), ["grease"] = P(KitchenLayout.GreaseSpot),
                    ["customerA"] = P(KitchenLayout.CustomerA), ["customerB"] = P(KitchenLayout.CustomerB), ["spawn"] = P(KitchenLayout.Spawn),
                },
                ["kinds"] = Enum.GetNames(typeof(ObjKind)),
                ["reach"] = KitchenWorld.Reach, ["bodyR"] = KitchenWorld.BodyRadius,
                ["chops"] = KitchenWorld.ChopsNeeded, ["stir"] = KitchenWorld.StirRadiansNeeded, ["wipe"] = KitchenWorld.WipeDistanceNeeded,
            };
        }

        // ============================================================== gameplay messages

        private bool IsSpectator(Seat s)
        {
            if (_match == null || !_match.Players.TryGet(s.Id, out var p)) return false;
            return p.Eliminated || p.Departed;
        }

        private void QueueInput(Seat seat, JsonElement msg)
        {
            if (_match == null || !_match.IsSimulationRunning) return;
            int c = Protocol.Int(msg, "c", -1);
            if (c < 0 || c >= BodyChannels.Count) return;
            var ch = (BodyChannel)c;
            if (!_match.Players.TryGet(seat.Id, out var session)) return;
            if (!_pendingInput.TryGetValue(seat.Id, out var perChannel)) _pendingInput[seat.Id] = perChannel = new Dictionary<BodyChannel, InputPacket>();
            bool action = Protocol.Bool(msg, "a");
            if (perChannel.TryGetValue(ch, out var prev) && prev.Action) action = true; // never lose a tap
            perChannel[ch] = new InputPacket
            {
                Sender = seat.Id,
                Epoch = session.SessionEpoch, // stamped by the server: only the seat's current connection reaches here
                Sequence = ++seat.Sequence,
                Channel = ch,
                AxisX = Protocol.Float(msg, "x"),
                AxisY = Protocol.Float(msg, "y"),
                Grab = Protocol.Bool(msg, "g"),
                Action = action,
            };
            if (perChannel.Count > BodyInputRouter.MaxPacketsPerPlayerPerTick) perChannel.Remove(perChannel.Keys.First());
        }

        /// <summary>Chat from active players reaches everyone; spectators (eliminated players, watchers) only reach spectators.</summary>
        private void Chat(Seat seat, string name, string text, bool spectator)
        {
            text = Protocol.CleanChat(text);
            if (text.Length == 0) return;
            if (seat != null)
            {
                if (seat.ChatTokens <= 0) { Error(seat.Connection, "Slow down: chat is rate limited."); return; }
                seat.ChatTokens--;
            }
            var msg = new Dictionary<string, object> { ["t"] = "chat", ["p"] = seat?.Id.Value ?? -1, ["name"] = name, ["text"] = text, ["spec"] = spectator };
            Broadcast(msg, spectatorsOnly: spectator);
        }

        private static readonly HashSet<string> Emotes = new HashSet<string> { "laugh", "panic", "sus", "sorry", "nice", "help" };

        private void Emote(Seat seat, string e)
        {
            if (e == null || !Emotes.Contains(e) || seat.PingTokens <= 0) return;
            seat.PingTokens--;
            Broadcast(new Dictionary<string, object> { ["t"] = "emote", ["p"] = seat.Id.Value, ["e"] = e }, spectatorsOnly: IsSpectator(seat));
        }

        private void Ping(Seat seat, JsonElement msg)
        {
            if (seat.PingTokens <= 0) return;
            seat.PingTokens--;
            float x = Math.Clamp(Protocol.Float(msg, "x"), 0f, KitchenLayout.Width);
            float y = Math.Clamp(Protocol.Float(msg, "y"), 0f, KitchenLayout.Depth);
            Broadcast(new Dictionary<string, object> { ["t"] = "ping", ["p"] = seat.Id.Value, ["x"] = Protocol.R(x), ["y"] = Protocol.R(y) }, spectatorsOnly: IsSpectator(seat));
        }

        private void Bookmark(Seat seat)
        {
            if (_match == null || !_worldIsLive || seat.Bookmarks >= MaxBookmarksPerPlayer) return;
            seat.Bookmarks++;
            _stats.Bookmarks.Add(new MatchStats.Highlight { At = _match.ActiveTick / (float)TickRate, Kind = "Bookmark", Text = seat.Name + " bookmarked this moment", Controller = seat.Id.Value });
            Send(seat.Connection, new Dictionary<string, object> { ["t"] = "toast", ["text"] = "Moment bookmarked" });
        }

        /// <summary>One locked-in guess of the Saboteur per player, revealed with the results. Has no effect on the vote.</summary>
        private void Predict(Seat seat, int target)
        {
            if (_match == null || _stats.Predictions.ContainsKey(seat.Id) || target == seat.Id.Value) return;
            if (!_match.Players.Contains(new PlayerId(target))) return;
            _stats.Predictions[seat.Id] = target.ToString();
            Send(seat.Connection, new Dictionary<string, object> { ["t"] = "toast", ["text"] = "Prediction locked in" });
        }

        // ============================================================== fan-out

        private void FlushEvents()
        {
            var log = _match.Log.All;
            for (; _logCursor < log.Count; _logCursor++)
            {
                var e = log[_logCursor];
                var d = Protocol.Event(e, TickRate);
                if (d == null) continue;
                string json = Protocol.Serialize(d);
                foreach (var s in _seats)
                    if (s.Connection != null && EventLog.IsVisibleTo(e, s.Id, IsSpectator(s))) s.Connection.Send(json);
                foreach (var w in _watchers)
                    if (EventLog.IsVisibleTo(e, PlayerId.None, true)) w.Connection.Send(json);
            }
        }

        private static object[] Fx(WorldEvent e)
            => new object[] { e.Kind.ToString(), Protocol.R(e.Pos.X), Protocol.R(e.Pos.Y), e.Channel.HasValue ? (int)e.Channel.Value : -1, e.Text };

        private void SendSnapshots()
        {
            var m = _match;
            var common = new Dictionary<string, object>
            {
                ["t"] = "s",
                ["k"] = m.ServerTick,
                ["at"] = Math.Round(m.ActiveTick / (double)TickRate, 2),
                ["ph"] = m.Phase.ToString(),
                ["rem"] = Math.Round(Math.Max(0, m.PhaseEndsAtServerTick - m.ServerTick) / (double)TickRate, 1),
                ["mis"] = Math.Round(m.MissionTicksRemaining / (double)TickRate, 1),
                ["live"] = _worldIsLive,
                ["ch"] = BodyChannels.All.Select(c => new[] { m.Router.OwnerOf(c).Value, m.Router.PilotOf(c).Value }).ToArray(),
                ["ts"] = m.Tasks.Tasks.Select(t => new object[] { t.State.ToString(), t.StepsCompleted }).ToArray(),
                ["pl"] = m.Players.All.Select(p => new[] { p.Id.Value, (p.Connected ? 1 : 0) | (p.Eliminated ? 2 : 0) | (p.Departed ? 4 : 0) | (p.IsBot ? 8 : 0) }).ToArray(),
                ["fx"] = _fx.ToArray(),
            };
            if (_world != null)
            {
                var w = _world;
                common["b"] = new Dictionary<string, object>
                {
                    ["p"] = new[] { Protocol.R(w.BodyPos.X), Protocol.R(w.BodyPos.Y) },
                    ["v"] = new[] { Protocol.R(w.BodyVel.X), Protocol.R(w.BodyVel.Y) },
                    ["f"] = Protocol.R(w.Facing), ["h"] = Protocol.R(w.HeadAngle), ["bal"] = Protocol.R(w.Balance),
                    ["fall"] = w.Fallen, ["cr"] = Protocol.R(w.Crouch), ["br"] = w.Brace, ["sp"] = w.Splits, ["lp"] = w.Limping,
                    ["st"] = Protocol.R(w.StepPhase),
                    ["hd"] = w.Hands.Select(h => new object[] { Protocol.R(h.Pos.X), Protocol.R(h.Pos.Y), h.Held, h.Steadying, h.Reaching }).ToArray(),
                    ["ft"] = w.Feet.Select(f => new[] { Protocol.R(f.Pos.X), Protocol.R(f.Pos.Y), Protocol.R(f.Lift) }).ToArray(),
                };
                common["o"] = w.Objects.Select(o => new object[]
                {
                    o.Id, (int)o.Kind, Protocol.R(o.Pos.X), Protocol.R(o.Pos.Y), Protocol.R(o.Z),
                    (o.OnCounter ? 1 : 0) | (o.Held ? 2 : 0) | (o.Available ? 0 : 4) | (o.Full ? 8 : 0) | (o.Chopped ? 16 : 0)
                        | (o.Veg ? 32 : 0) | (o.SoupReady ? 64 : 0) | (o.FlyTimer > 0 ? 128 : 0),
                    Protocol.R(o.Wobble), o.Contents.Count,
                }).ToArray();
                common["w"] = new Dictionary<string, object>
                {
                    ["dial"] = w.Dial, ["chop"] = w.ChopCount, ["stir"] = Protocol.R(w.StirAccum), ["wipe"] = Protocol.R(w.WipeDone),
                    ["pud"] = w.Puddles.Select(p => new[] { Protocol.R(p.Pos.X), Protocol.R(p.Pos.Y), Protocol.R(p.Radius) }).ToArray(),
                    ["chaos"] = w.Chaos.ToString(), ["warn"] = w.ChaosWarning, ["cpos"] = new[] { Protocol.R(w.ChaosPos.X), Protocol.R(w.ChaosPos.Y) },
                    ["cart"] = w.Chaos == ChaosKind.Cart && !w.ChaosWarning ? new[] { Protocol.R(w.CartPos.X), Protocol.R(w.CartPos.Y) } : null,
                    ["dark"] = w.Dark,
                    ["ping"] = w.PingPos.HasValue && w.PingTimer > 0 ? new[] { Protocol.R(w.PingPos.Value.X), Protocol.R(w.PingPos.Value.Y) } : null,
                };
            }
            _fx.Clear();

            string body = Protocol.Serialize(common);
            body = body.Substring(0, body.Length - 1); // reopen the object for per-recipient fields
            foreach (var s in _seats)
                if (s.Connection != null) s.Connection.Send(Personal(body, s.Id, IsSpectator(s)));
            foreach (var w in _watchers) w.Connection.Send(Personal(body, PlayerId.None, true));
        }

        /// <summary>The recipient-specific tail of a snapshot. Everything secret in a snapshot is decided here.</summary>
        private string Personal(string body, PlayerId you, bool spectator)
        {
            var m = _match;
            var sb = new StringBuilder(body);
            var mine = BodyChannels.All.Where(c => you.IsValid && m.Router.GetEffective(c).Controller == you && m.Router.GetEffective(c).Source != ControlSource.AutomaticAssist).Select(c => (int)c);
            sb.Append(",\"my\":[").Append(string.Join(",", mine)).Append(']');

            // The recipe card and the right customer are read by the Head: only whoever drives the head
            // (and spectators) gets them, so the crew depends on the Head telling the truth.
            if (_world != null && _worldIsLive) // the warm-up practice kitchen has a different (meaningless) recipe
            {
                var head = m.Router.GetEffective(BodyChannel.Head);
                bool headIsYou = you.IsValid && head.Controller == you && head.Source != ControlSource.AutomaticAssist;
                bool headAuto = head.Source == ControlSource.AutomaticAssist;
                if (spectator || headAuto || (headIsYou && _world.HeadLooksAt(KitchenLayout.RecipeCard)))
                    sb.Append(",\"rec\":").Append(_world.Recipe);
                if (spectator || headAuto || (headIsYou && (_world.HeadLooksAt(KitchenLayout.CustomerA) || _world.HeadLooksAt(KitchenLayout.CustomerB))))
                    sb.Append(",\"cust\":").Append(_world.CorrectCustomer);
            }

            if (you.IsValid && m.Players.TryGet(you, out var p) && p.ServerRole == Role.Saboteur && !spectator)
            {
                var h = m.Hijack;
                var sab = new Dictionary<string, object>
                {
                    ["charges"] = h.Charges, ["cd"] = Math.Round(h.CooldownRemainingTicks(m.ActiveTick) / (double)TickRate, 1),
                    ["enabled"] = h.Enabled && !h.Suspended,
                    ["active"] = h.Active == null ? -1 : (int)h.Active.Channel,
                };
                sb.Append(",\"sab\":").Append(Protocol.Serialize(sab));
            }
            sb.Append('}');
            return sb.ToString();
        }

        private void BroadcastLobby()
        {
            foreach (var s in _seats)
                if (s.Connection != null) s.Connection.Send(Protocol.Serialize(LobbyJson(s.Id)));
            foreach (var w in _watchers) w.Connection.Send(Protocol.Serialize(LobbyJson(PlayerId.None)));
        }

        private Dictionary<string, object> LobbyJson(PlayerId you) => new Dictionary<string, object>
        {
            ["t"] = "lobby",
            ["code"] = Code,
            ["you"] = you.Value,
            ["host"] = _host.Value,
            ["inMatch"] = _match != null,
            ["seats"] = _seats.Select(s => new Dictionary<string, object>
            {
                ["id"] = s.Id.Value, ["name"] = s.Name, ["bot"] = s.IsBot, ["ready"] = s.IsBot || s.Ready || s.Id == _host,
                ["connected"] = s.Connected, ["color"] = s.Color,
            }).ToArray(),
            ["watchers"] = _watchers.Count,
            ["settings"] = new Dictionary<string, object> { ["length"] = (int)Length, ["botsSab"] = BotsCanSabotage, ["chaos"] = ChaosEnabled },
            ["canStart"] = CanStart(),
            ["played"] = _matchesPlayed,
        };

        private void Broadcast(Dictionary<string, object> msg, bool spectatorsOnly)
        {
            string json = Protocol.Serialize(msg);
            foreach (var s in _seats)
                if (s.Connection != null && (!spectatorsOnly || IsSpectator(s))) s.Connection.Send(json);
            foreach (var w in _watchers) w.Connection.Send(json);
        }

        private static void Send(IClientConnection c, Dictionary<string, object> msg) => c?.Send(Protocol.Serialize(msg));

        private static void Error(IClientConnection c, string text) => Send(c, new Dictionary<string, object> { ["t"] = "err", ["text"] = text });

        /// <summary>For tests and diagnostics.</summary>
        public Seat FindSeat(IClientConnection c) => SeatOf(c);
    }
}
