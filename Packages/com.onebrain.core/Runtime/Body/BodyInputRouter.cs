using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    /// <summary>
    /// One client input message. <see cref="Sender"/> is stamped by the server transport from
    /// the authenticated connection, never read from the payload.
    /// </summary>
    public struct InputPacket
    {
        public PlayerId Sender;
        public int Epoch;
        public uint Sequence;
        public BodyChannel Channel;
        /// <summary>Channel-specific 2D intent (reach direction, step direction, look, lean). Range [-1, 1].</summary>
        public float AxisX;
        public float AxisY;
        public bool Grab;
        /// <summary>Context action (operate, throw, crouch, scan...).</summary>
        public bool Action;
    }

    /// <summary>Sanitized intent that the physics layer applies to a channel.</summary>
    public struct ChannelInput
    {
        public float AxisX;
        public float AxisY;
        public bool Grab;
        public bool Action;

        public static readonly ChannelInput Neutral = default;

        public override string ToString() => "(" + AxisX.ToString("0.00") + "," + AxisY.ToString("0.00") + (Grab ? ",grab" : "") + (Action ? ",act" : "") + ")";
    }

    public enum ControlSource
    {
        /// <summary>Simulation paused (meetings, results): physics layer must not apply forces from input.</summary>
        Frozen = 0,
        /// <summary>Predictable automatic assistance (neutral pose, balance, assisted stepping).</summary>
        AutomaticAssist = 1,
        /// <summary>The channel's assigned owner.</summary>
        Owner = 2,
        /// <summary>A teammate temporarily driving a vacated channel.</summary>
        Pilot = 3,
        /// <summary>The Saboteur during a Body Hijack. Indistinguishable from Owner to public observers.</summary>
        Hijacker = 4,
    }

    public struct EffectiveControl
    {
        public BodyChannel Channel;
        public ControlSource Source;
        /// <summary>Player whose input drives the channel, or None for Frozen/AutomaticAssist.</summary>
        public PlayerId Controller;
        public ChannelInput Input;
        /// <summary>True when a human controller has given no meaningful input for <see cref="BalanceConfig.InactivitySeconds"/>; physics should blend in extra assistance.</summary>
        public bool Idle;
    }

    public enum InputRejection
    {
        Accepted = 0,
        UnknownSender,
        SenderNotActive,
        StaleEpoch,
        StaleSequence,
        InvalidNumbers,
        RateLimited,
        InputsDisabled,
        NotController,
    }

    /// <summary>
    /// Server-side input authority. The physical ragdoll is never re-owned on the network;
    /// a hijack only changes which authenticated player's packets are accepted for a channel.
    /// Invariant: at every moment each channel has exactly one effective source.
    /// </summary>
    public sealed class BodyInputRouter
    {
        public const int MaxPacketsPerPlayerPerTick = 4;
        private const float AxisDeadzone = 0.1f;

        private sealed class ChannelState
        {
            public PlayerId Owner = PlayerId.None;
            public PlayerId Pilot = PlayerId.None;
            public PlayerId Hijacker = PlayerId.None;
            public ControlSource Source = ControlSource.Frozen;
            public PlayerId Controller = PlayerId.None;
            public ChannelInput Input;
            public int LastMeaningfulActiveTick;
        }

        private struct ControlSpan
        {
            public int StartActiveTick;
            public PlayerId Controller;
            public ControlSource Source;
        }

        private readonly PlayerRegistry _players;
        private readonly BalanceConfig _config;
        private readonly ChannelState[] _channels = new ChannelState[BodyChannels.Count];
        private readonly List<ControlSpan>[] _history = new List<ControlSpan>[BodyChannels.Count];
        private readonly Dictionary<PlayerId, long> _lastSequence = new Dictionary<PlayerId, long>();
        private readonly Dictionary<PlayerId, int> _packetsThisTick = new Dictionary<PlayerId, int>();
        private int _rateTick = -1;

        public int ServerTick { get; private set; }
        public int ActiveTick { get; private set; }
        public bool InputsEnabled { get; private set; }

        public BodyInputRouter(PlayerRegistry players, BalanceConfig config)
        {
            _players = players;
            _config = config;
            for (int i = 0; i < BodyChannels.Count; i++)
            {
                _channels[i] = new ChannelState();
                _history[i] = new List<ControlSpan>();
            }
        }

        // ------------------------------------------------------------------ configuration

        public void AssignOwners(IReadOnlyDictionary<PlayerId, List<BodyChannel>> assignment)
        {
            foreach (var cs in _channels) cs.Owner = PlayerId.None;
            foreach (var kv in assignment)
                foreach (var ch in kv.Value)
                {
                    if (_channels[(int)ch].Owner.IsValid) throw new InvalidOperationException(ch + " assigned twice");
                    _channels[(int)ch].Owner = kv.Key;
                }
            RefreshAll();
        }

        public PlayerId OwnerOf(BodyChannel ch) => _channels[(int)ch].Owner;
        public PlayerId PilotOf(BodyChannel ch) => _channels[(int)ch].Pilot;
        public PlayerId HijackerOf(BodyChannel ch) => _channels[(int)ch].Hijacker;

        public void SetClock(int serverTick, int activeTick)
        {
            ServerTick = serverTick;
            ActiveTick = activeTick;
        }

        public void SetInputsEnabled(bool enabled)
        {
            if (InputsEnabled == enabled) return;
            InputsEnabled = enabled;
            RefreshAll();
        }

        // ------------------------------------------------------------------ control changes

        internal void BeginHijack(BodyChannel target, PlayerId hijacker)
        {
            var cs = _channels[(int)target];
            if (cs.Hijacker.IsValid) throw new InvalidOperationException("Channel already hijacked");
            foreach (var other in _channels)
                if (other.Hijacker == hijacker) throw new InvalidOperationException("Hijacker already holds a channel");
            cs.Hijacker = hijacker;
            RefreshAll(); // hijacker's own channels also change (to assistance)
        }

        internal void EndHijack(BodyChannel target)
        {
            _channels[(int)target].Hijacker = PlayerId.None;
            RefreshAll();
        }

        /// <summary>Whether <paramref name="player"/> may pick up <paramref name="ch"/> as a temporary pilot.</summary>
        public bool IsVacant(BodyChannel ch)
        {
            var cs = _channels[(int)ch];
            if (!cs.Owner.IsValid) return false; // never-owned channels (4p Head/Torso) stay on assistance
            var owner = _players.Get(cs.Owner);
            return owner.Eliminated || owner.Departed || owner.IsBot;
        }

        internal void SetPilot(BodyChannel ch, PlayerId pilot)
        {
            _channels[(int)ch].Pilot = pilot;
            RefreshAll();
        }

        internal void ClearPilotsOf(PlayerId player)
        {
            bool changed = false;
            foreach (var cs in _channels)
                if (cs.Pilot == player) { cs.Pilot = PlayerId.None; changed = true; }
            if (changed) RefreshAll();
        }

        public BodyChannel? PilotedChannelOf(PlayerId player)
        {
            for (int i = 0; i < _channels.Length; i++) if (_channels[i].Pilot == player) return (BodyChannel)i;
            return null;
        }

        /// <summary>Call after any connection / elimination change.</summary>
        public void RefreshAll()
        {
            for (int i = 0; i < _channels.Length; i++) Refresh((BodyChannel)i);
        }

        private bool IsHijackingElsewhere(PlayerId player)
        {
            foreach (var cs in _channels) if (cs.Hijacker == player) return true;
            return false;
        }

        private bool IsBot(PlayerId p) => _players.TryGet(p, out var s) && s.IsBot;

        private bool CanDrive(PlayerId p) => p.IsValid && _players.TryGet(p, out var s) && s.IsActive && !IsHijackingElsewhere(p);

        private void Refresh(BodyChannel ch)
        {
            var cs = _channels[(int)ch];
            ControlSource source;
            PlayerId controller;

            if (!InputsEnabled) { source = ControlSource.Frozen; controller = PlayerId.None; }
            else if (cs.Hijacker.IsValid && _players.TryGet(cs.Hijacker, out var hj) && hj.IsActive) { source = ControlSource.Hijacker; controller = cs.Hijacker; }
            else if (CanDrive(cs.Owner) && !IsBot(cs.Owner)) { source = ControlSource.Owner; controller = cs.Owner; }
            else if (CanDrive(cs.Pilot)) { source = ControlSource.Pilot; controller = cs.Pilot; }
            else { source = ControlSource.AutomaticAssist; controller = PlayerId.None; }

            if (source == cs.Source && controller == cs.Controller) return;

            // Safe transition: stop motion intent but keep the grip state, so a hand holding a
            // cake does not let go merely because input authority changed. The new controller's
            // first packet decides what happens next.
            cs.Input = new ChannelInput { Grab = cs.Input.Grab };
            cs.Source = source;
            cs.Controller = controller;
            cs.LastMeaningfulActiveTick = ActiveTick;

            var hist = _history[(int)ch];
            var span = new ControlSpan { StartActiveTick = ActiveTick, Controller = controller, Source = source };
            if (hist.Count > 0 && hist[hist.Count - 1].StartActiveTick == ActiveTick) hist[hist.Count - 1] = span;
            else hist.Add(span);
        }

        // ------------------------------------------------------------------ input intake

        public InputRejection Submit(InputPacket packet)
        {
            if (!_players.TryGet(packet.Sender, out var session)) return InputRejection.UnknownSender;
            if (!session.IsActive) return InputRejection.SenderNotActive;
            if (packet.Epoch != session.SessionEpoch) return InputRejection.StaleEpoch;
            if (!_lastSequence.TryGetValue(packet.Sender, out long last)) last = -1;
            if (packet.Sequence <= last) return InputRejection.StaleSequence;
            if (!IsFinite(packet.AxisX) || !IsFinite(packet.AxisY) || (int)packet.Channel < 0 || (int)packet.Channel >= BodyChannels.Count)
                return InputRejection.InvalidNumbers;

            if (_rateTick != ServerTick) { _packetsThisTick.Clear(); _rateTick = ServerTick; }
            _packetsThisTick.TryGetValue(packet.Sender, out int count);
            if (count >= MaxPacketsPerPlayerPerTick) return InputRejection.RateLimited;
            _packetsThisTick[packet.Sender] = count + 1;
            _lastSequence[packet.Sender] = packet.Sequence;

            if (!InputsEnabled) return InputRejection.InputsDisabled;
            var cs = _channels[(int)packet.Channel];
            if (cs.Controller != packet.Sender) return InputRejection.NotController;

            float x = Clamp(packet.AxisX), y = Clamp(packet.AxisY);
            float mag = (float)Math.Sqrt(x * x + y * y);
            if (mag > 1f) { x /= mag; y /= mag; }

            var next = new ChannelInput { AxisX = x, AxisY = y, Grab = packet.Grab, Action = packet.Action };
            if (mag > AxisDeadzone || next.Action || next.Grab != cs.Input.Grab) cs.LastMeaningfulActiveTick = ActiveTick;
            cs.Input = next;
            return InputRejection.Accepted;
        }

        /// <summary>Clears sequence tracking so a reconnected client (new epoch) can start from zero.</summary>
        internal void ResetSequence(PlayerId player) => _lastSequence.Remove(player);

        // ------------------------------------------------------------------ queries

        public EffectiveControl GetEffective(BodyChannel ch)
        {
            var cs = _channels[(int)ch];
            bool human = cs.Source == ControlSource.Owner || cs.Source == ControlSource.Pilot || cs.Source == ControlSource.Hijacker;
            return new EffectiveControl
            {
                Channel = ch,
                Source = cs.Source,
                Controller = cs.Controller,
                Input = cs.Source == ControlSource.Frozen || cs.Source == ControlSource.AutomaticAssist ? ChannelInput.Neutral : cs.Input,
                Idle = human && ActiveTick - cs.LastMeaningfulActiveTick > _config.ToTicks(_config.InactivitySeconds),
            };
        }

        public bool IsChannelHijacked(BodyChannel ch) => _channels[(int)ch].Hijacker.IsValid;

        /// <summary>
        /// All controllers (PlayerId.None = assistance/frozen) that drove <paramref name="ch"/> at any
        /// point in the active-tick window [from, to]. Used for evidence and mission attribution.
        /// </summary>
        public HashSet<PlayerId> ControllersDuring(BodyChannel ch, int fromActiveTick, int toActiveTick)
        {
            var result = new HashSet<PlayerId>();
            var hist = _history[(int)ch];
            for (int i = 0; i < hist.Count; i++)
            {
                int start = hist[i].StartActiveTick;
                int end = i + 1 < hist.Count ? hist[i + 1].StartActiveTick : int.MaxValue; // exclusive
                bool zeroLength = i + 1 < hist.Count && end == start;
                if (zeroLength) continue;
                if (start <= toActiveTick && end > fromActiveTick) result.Add(hist[i].Controller);
            }
            return result;
        }

        /// <summary>Consistency checks used by soak tests. Empty list means healthy.</summary>
        public List<string> CheckInvariants()
        {
            var errors = new List<string>();
            int hijacks = 0;
            for (int i = 0; i < _channels.Length; i++)
            {
                var cs = _channels[i];
                var ch = (BodyChannel)i;
                if (cs.Hijacker.IsValid) hijacks++;
                if (!InputsEnabled && cs.Source != ControlSource.Frozen) errors.Add(ch + " not frozen while inputs disabled");
                if (cs.Source == ControlSource.Hijacker && cs.Controller != cs.Hijacker) errors.Add(ch + " hijack controller mismatch");
                if (cs.Controller.IsValid)
                {
                    var s = _players.Get(cs.Controller);
                    if (!s.IsActive) errors.Add(ch + " driven by inactive player " + cs.Controller);
                    if (cs.Source != ControlSource.Hijacker && IsHijackingElsewhere(cs.Controller)) errors.Add(ch + " driven by a player who is hijacking another channel");
                }
            }
            if (hijacks > 1) errors.Add("More than one simultaneous hijack");
            return errors;
        }

        private static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        private static float Clamp(float v) => v < -1f ? -1f : (v > 1f ? 1f : v);
    }
}
