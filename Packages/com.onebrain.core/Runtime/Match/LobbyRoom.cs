using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    public enum LobbyJoinResult { Joined = 0, RoomFull, AlreadyJoined, MatchInProgress }

    /// <summary>
    /// Private room: join by code, ready up, start, and rematch without recreating the room.
    /// Transport/relay concerns (how a code maps to a host) live in the networking layer.
    /// </summary>
    public sealed class LobbyRoom
    {
        private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O/1/I confusion

        private readonly List<PlayerSlot> _members = new List<PlayerSlot>();
        private readonly HashSet<PlayerId> _ready = new HashSet<PlayerId>();
        private readonly DeterministicRandom _rng;

        public readonly string Code;
        public readonly PlayerId Host;
        public BalanceConfig Config;
        public MapDefinition Map;
        public readonly RoleHistory History = new RoleHistory();
        public MatchController CurrentMatch { get; private set; }
        public int MatchesPlayed { get; private set; }
        public IReadOnlyList<PlayerSlot> Members => _members;

        public LobbyRoom(PlayerSlot host, ulong seed, BalanceConfig config = null, MapDefinition map = null)
        {
            _rng = new DeterministicRandom(seed);
            Code = GenerateCode(_rng);
            Host = host.Id;
            Config = config ?? new BalanceConfig();
            Map = map ?? KitchenCatastrophe.Create();
            _members.Add(host);
        }

        public static string GenerateCode(DeterministicRandom rng)
        {
            var chars = new char[6];
            for (int i = 0; i < chars.Length; i++) chars[i] = CodeAlphabet[rng.NextInt(CodeAlphabet.Length)];
            return new string(chars);
        }

        public bool InMatch => CurrentMatch != null && CurrentMatch.Phase != MatchPhase.Results;

        public LobbyJoinResult Join(PlayerSlot player)
        {
            if (InMatch) return LobbyJoinResult.MatchInProgress;
            foreach (var m in _members) if (m.Id == player.Id) return LobbyJoinResult.AlreadyJoined;
            if (_members.Count >= RoleAssignmentService.MaxPlayers) return LobbyJoinResult.RoomFull;
            _members.Add(player);
            return LobbyJoinResult.Joined;
        }

        public void Leave(PlayerId player)
        {
            _members.RemoveAll(m => m.Id == player);
            _ready.Remove(player);
            if (InMatch) CurrentMatch.OnPlayerDisconnected(player);
        }

        public void SetReady(PlayerId player, bool ready)
        {
            if (ready) _ready.Add(player); else _ready.Remove(player);
        }

        public bool CanStart
        {
            get
            {
                if (InMatch || _members.Count < RoleAssignmentService.MinPlayers) return false;
                foreach (var m in _members) if (!m.IsBot && !_ready.Contains(m.Id)) return false;
                return true;
            }
        }

        /// <summary>Starts a match (or a rematch). Only the host may start.</summary>
        public MatchController Start(PlayerId requester)
        {
            if (requester != Host) throw new InvalidOperationException("Only the host can start the match.");
            if (!CanStart) throw new InvalidOperationException("Need 4-6 ready players and no match in progress.");
            CurrentMatch = new MatchController(Config, Map, _members, _rng.NextULong(), History);
            MatchesPlayed++;
            _ready.Clear(); // everyone readies again for the rematch
            return CurrentMatch;
        }
    }
}
