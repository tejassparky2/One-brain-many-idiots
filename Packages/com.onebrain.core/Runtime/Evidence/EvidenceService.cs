using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    public enum PhysicalEventKind
    {
        ObjectReleased = 0,
        ObjectBroken,
        ObjectSpilled,
        CharacterFell,
        WrongDelivery,
        WrongItemScanned,
        BalanceDisruption,
    }

    /// <summary>
    /// A confirmed physical fact reported by authoritative server physics/trigger code.
    /// It says what happened and which channel produced it, never why.
    /// </summary>
    public struct PhysicalEvent
    {
        public PhysicalEventKind Kind;
        /// <summary>Channel that physically caused it (hand that released, leg that slipped). Null if not attributable.</summary>
        public BodyChannel? Channel;
        public string ObjectId;
        public string ObjectTag;
        public string TaskId;
    }

    [Serializable]
    public sealed class Incident
    {
        public int Id;
        public int ActiveTick;
        public PhysicalEventKind Kind;
        public BodyChannel? Channel;
        public string ObjectId;

        public string Describe(int tickRate)
        {
            string who = Channel.HasValue ? " by " + BodyChannels.DisplayName(Channel.Value) : "";
            string what;
            switch (Kind)
            {
                case PhysicalEventKind.ObjectReleased: what = ObjectId + " released" + who; break;
                case PhysicalEventKind.ObjectBroken: what = ObjectId + " broken" + who; break;
                case PhysicalEventKind.ObjectSpilled: what = ObjectId + " spilled" + who; break;
                case PhysicalEventKind.CharacterFell: what = "Character fell" + (Channel.HasValue ? " (" + BodyChannels.DisplayName(Channel.Value) + " lost footing)" : ""); break;
                case PhysicalEventKind.WrongDelivery: what = ObjectId + " delivered to the wrong place" + who; break;
                case PhysicalEventKind.WrongItemScanned: what = "Wrong item scanned: " + ObjectId + who; break;
                default: what = "Unexpected balance disruption" + who; break;
            }
            return TimeFormat.Clock(ActiveTick, tickRate) + " - " + what;
        }

        public override string ToString() => Describe(50);
    }

    /// <summary>A coordination-interference trace: the hijacker is one of the candidates. Never fabricated, never conclusive.</summary>
    [Serializable]
    public sealed class InterferenceTrace
    {
        public int Id;
        /// <summary>Rounded down to 10 seconds so it can't be matched to the exact incident tick.</summary>
        public int ApproxActiveTick;
        public List<PlayerId> Candidates = new List<PlayerId>();

        public override string ToString() => "Interference near " + TimeFormat.Clock(ApproxActiveTick, 50) + " originated from one of " + string.Join(", ", Candidates);
    }

    /// <summary>
    /// Builds the three evidence layers: public incidents, private observations and
    /// probabilistic interference traces. It labels nothing as sabotage.
    /// </summary>
    public sealed class EvidenceService
    {
        private readonly BalanceConfig _config;
        private readonly PlayerRegistry _players;
        private readonly BodyInputRouter _router;
        private readonly DeterministicRandom _rng;
        private readonly Action<GameEvent> _emit;

        private readonly List<Incident> _incidents = new List<Incident>();
        private readonly List<InterferenceTrace> _traces = new List<InterferenceTrace>();
        private HashSet<PlayerId> _traceIntersection;
        private int _incidentsReported;
        private int _tracesReported;

        public IReadOnlyList<Incident> Incidents => _incidents;
        public IReadOnlyList<InterferenceTrace> Traces => _traces;

        public EvidenceService(BalanceConfig config, PlayerRegistry players, BodyInputRouter router, DeterministicRandom rng, Action<GameEvent> emit)
        {
            _config = config;
            _players = players;
            _router = router;
            _rng = rng;
            _emit = emit;
        }

        public Incident RecordIncident(PhysicalEvent evt, int activeTick)
        {
            var inc = new Incident { Id = _incidents.Count + 1, ActiveTick = activeTick, Kind = evt.Kind, Channel = evt.Channel, ObjectId = evt.ObjectId ?? "object" };
            _incidents.Add(inc);

            // Layer 2: the channel's owner privately learns whether their own input drove it.
            if (evt.Channel.HasValue)
            {
                var owner = _router.OwnerOf(evt.Channel.Value);
                if (owner.IsValid && _players.Get(owner).InMatch)
                {
                    int window = _config.ToTicks(_config.SabotageAttributionWindowSeconds);
                    var controllers = _router.ControllersDuring(evt.Channel.Value, activeTick - window, activeTick);
                    bool solelyOwner = controllers.Count == 1 && controllers.Contains(owner);
                    _emit(new PrivateObservationEvent { Audience = Audience.To(owner), IncidentId = inc.Id, Channel = evt.Channel.Value, YouWereInControl = solelyOwner });
                }
            }
            return inc;
        }

        /// <summary>
        /// Maybe leave a trace. The candidate set always contains the true hijacker plus at least one
        /// innocent decoy, and decoys are chosen so the intersection of all traces never shrinks to a
        /// single player: deduction must still need discussion and voting.
        /// </summary>
        public void OnHijackStarted(HijackRecord record)
        {
            if (_rng.NextDouble() >= _config.InterferenceTraceChance) return;

            var pool = new List<PlayerId>();
            foreach (var p in _players.All) if (p.InMatch && p.Id != record.Saboteur) pool.Add(p.Id);

            var required = new List<PlayerId>();
            if (_traceIntersection != null)
            {
                foreach (var p in pool) if (_traceIntersection.Contains(p)) required.Add(p);
                if (required.Count == 0) return; // any trace would now pinpoint the saboteur: leave none
            }
            if (pool.Count < _config.TraceMinCandidates - 1) return;

            int decoys = _config.TraceMinCandidates - 1 + _rng.NextInt(_config.TraceMaxCandidates - _config.TraceMinCandidates + 1);
            decoys = Math.Min(decoys, pool.Count);

            var chosen = new List<PlayerId>();
            if (required.Count > 0) chosen.Add(required[_rng.NextInt(required.Count)]);
            var rest = new List<PlayerId>();
            foreach (var p in pool) if (!chosen.Contains(p)) rest.Add(p);
            _rng.Shuffle(rest);
            for (int i = 0; chosen.Count < decoys && i < rest.Count; i++) chosen.Add(rest[i]);
            chosen.Add(record.Saboteur);
            chosen.Sort();

            int bucket = _config.ToTicks(10f);
            var trace = new InterferenceTrace { Id = _traces.Count + 1, ApproxActiveTick = record.StartActiveTick / bucket * bucket, Candidates = chosen };
            _traces.Add(trace);
            record.LeftTrace = true;

            var set = new HashSet<PlayerId>(chosen);
            if (_traceIntersection == null) _traceIntersection = set;
            else _traceIntersection.IntersectWith(set);
        }

        /// <summary>Everything new since the previous meeting, for the public meeting board.</summary>
        public void FillBoard(MeetingBoardEvent board)
        {
            for (int i = _incidentsReported; i < _incidents.Count; i++) board.Incidents.Add(_incidents[i]);
            for (int i = _tracesReported; i < _traces.Count; i++) board.Traces.Add(_traces[i]);
            _incidentsReported = _incidents.Count;
            _tracesReported = _traces.Count;
        }
    }
}
