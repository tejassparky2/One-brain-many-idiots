using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    /// <summary>
    /// Authoritative per-player state. This object lives only on the server; the networking
    /// layer replicates public fields (name, connected, eliminated, channels) explicitly and
    /// must never serialize <see cref="Role"/>.
    /// </summary>
    public sealed class PlayerSession
    {
        public readonly PlayerId Id;
        public readonly string DisplayName;

        internal Role Role = Role.Crew;
        public bool Connected = true;
        public bool Eliminated;
        /// <summary>Left permanently (grace period expired).</summary>
        public bool Departed;
        public int DisconnectedAtServerTick = -1;
        /// <summary>Incremented on every verified reconnection; input packets from older epochs are discarded.</summary>
        public int SessionEpoch;
        public readonly List<BodyChannel> AssignedChannels = new List<BodyChannel>();

        public PlayerSession(PlayerId id, string displayName)
        {
            Id = id;
            DisplayName = displayName ?? id.ToString();
        }

        /// <summary>May currently drive body channels and vote.</summary>
        public bool IsActive => Connected && !Eliminated && !Departed;

        /// <summary>Still part of the round (not eliminated or departed), even if temporarily disconnected.</summary>
        public bool InMatch => !Eliminated && !Departed;

        public override string ToString() => DisplayName + "(" + Id + ")";
    }

    public sealed class PlayerRegistry
    {
        private readonly Dictionary<PlayerId, PlayerSession> _byId = new Dictionary<PlayerId, PlayerSession>();
        private readonly List<PlayerSession> _ordered = new List<PlayerSession>();

        public IReadOnlyList<PlayerSession> All => _ordered;
        public int Count => _ordered.Count;

        public PlayerSession Add(PlayerId id, string name)
        {
            if (_byId.ContainsKey(id)) throw new ArgumentException("Duplicate player " + id);
            var s = new PlayerSession(id, name);
            _byId.Add(id, s);
            _ordered.Add(s);
            return s;
        }

        public bool TryGet(PlayerId id, out PlayerSession session) => _byId.TryGetValue(id, out session);

        public PlayerSession Get(PlayerId id)
        {
            if (!_byId.TryGetValue(id, out var s)) throw new KeyNotFoundException("Unknown player " + id);
            return s;
        }

        public bool Contains(PlayerId id) => _byId.ContainsKey(id);

        public PlayerSession Saboteur
        {
            get
            {
                foreach (var p in _ordered) if (p.Role == Role.Saboteur) return p;
                return null;
            }
        }

        internal bool IsSaboteur(PlayerId id) => _byId.TryGetValue(id, out var s) && s.Role == Role.Saboteur;
    }
}
