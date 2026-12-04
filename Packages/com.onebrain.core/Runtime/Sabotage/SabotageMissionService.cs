using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    [Serializable]
    public sealed class SecretMissionDefinition
    {
        public string Id;
        public string MapId;
        public string Description;
        /// <summary>Mission becomes active when this task is no longer Locked. Null/empty = active from the start.</summary>
        public string ActivatesWithTask;
        /// <summary>Mission expires once this task is Completed (the opportunity is gone).</summary>
        public string ExpiresWhenTaskCompleted;
        public PhysicalEventKind RequiredEvent;
        /// <summary>Object tag that must be involved; null/empty = any.</summary>
        public string RequiredObjectTag;
        public int ScoreReward = 100;
        public bool GrantsBonusCharge = true;
        public int MaxCompletions = 1;
    }

    public enum SecretMissionState { Pending = 0, Active, Completed, Expired, Void }

    public sealed class SecretMissionRuntime
    {
        public readonly SecretMissionDefinition Definition;
        public SecretMissionState State = SecretMissionState.Pending;
        public int Completions;
        public SecretMissionRuntime(SecretMissionDefinition d) { Definition = d; }
    }

    /// <summary>
    /// Server-validated secret objectives. Credit is awarded only when the Saboteur was the sole
    /// effective controller of the causing channel throughout the attribution window. Anything
    /// ambiguous (mixed control, unattributed channel, auto-assist) earns nothing.
    /// </summary>
    public sealed class SabotageMissionService
    {
        private readonly BalanceConfig _config;
        private readonly PlayerRegistry _players;
        private readonly BodyInputRouter _router;
        private readonly HijackService _hijack;
        private readonly Action<GameEvent> _emit;
        private readonly List<SecretMissionRuntime> _missions = new List<SecretMissionRuntime>();

        public IReadOnlyList<SecretMissionRuntime> Missions => _missions;
        public int SabotageScore { get; private set; }
        public bool Enabled { get; private set; } = true;

        public SabotageMissionService(BalanceConfig config, PlayerRegistry players, BodyInputRouter router, HijackService hijack, Action<GameEvent> emit)
        {
            _config = config;
            _players = players;
            _router = router;
            _hijack = hijack;
            _emit = emit;
        }

        /// <summary>Choose missions that are possible on this map and not already expired.</summary>
        public void Assign(string mapId, IEnumerable<SecretMissionDefinition> library, TaskManager tasks, DeterministicRandom rng)
        {
            var eligible = new List<SecretMissionDefinition>();
            foreach (var m in library)
            {
                if (m.MapId != mapId) continue;
                if (!string.IsNullOrEmpty(m.ExpiresWhenTaskCompleted))
                {
                    var t = tasks.Get(m.ExpiresWhenTaskCompleted);
                    if (t == null || t.State == TaskState.Completed) continue;
                }
                if (!string.IsNullOrEmpty(m.ActivatesWithTask) && tasks.Get(m.ActivatesWithTask) == null) continue;
                eligible.Add(m);
            }
            rng.Shuffle(eligible);
            for (int i = 0; i < eligible.Count && i < _config.SecretMissionsPerMatch; i++) _missions.Add(new SecretMissionRuntime(eligible[i]));
        }

        public void Update(TaskManager tasks)
        {
            if (!Enabled) return;
            foreach (var m in _missions)
            {
                if (m.State != SecretMissionState.Pending && m.State != SecretMissionState.Active) continue;
                var exp = m.Definition.ExpiresWhenTaskCompleted;
                if (!string.IsNullOrEmpty(exp) && tasks.Get(exp).State == TaskState.Completed) { Set(m, SecretMissionState.Expired, null); continue; }
                if (m.State == SecretMissionState.Pending)
                {
                    var act = m.Definition.ActivatesWithTask;
                    if (string.IsNullOrEmpty(act) || tasks.Get(act).State != TaskState.Locked) Set(m, SecretMissionState.Active, null);
                }
            }
        }

        public void OnPhysicalEvent(PhysicalEvent evt, int activeTick)
        {
            if (!Enabled || !evt.Channel.HasValue) return;
            var sab = _players.Saboteur;
            if (sab == null) return;

            foreach (var m in _missions)
            {
                if (m.State != SecretMissionState.Active) continue;
                if (m.Definition.RequiredEvent != evt.Kind) continue;
                if (!string.IsNullOrEmpty(m.Definition.RequiredObjectTag) && m.Definition.RequiredObjectTag != evt.ObjectTag) continue;

                int window = _config.ToTicks(_config.SabotageAttributionWindowSeconds);
                var controllers = _router.ControllersDuring(evt.Channel.Value, activeTick - window, activeTick);
                if (controllers.Count != 1 || !controllers.Contains(sab.Id)) continue; // unrelated accident or ambiguous: no credit

                m.Completions++;
                SabotageScore += m.Definition.ScoreReward;
                string note = "+" + m.Definition.ScoreReward + " sabotage score";
                if (m.Definition.GrantsBonusCharge && _hijack.TryGrantBonusCharge()) note += ", +1 hijack charge";
                if (m.Completions >= m.Definition.MaxCompletions) Set(m, SecretMissionState.Completed, note);
                else _emit(new SecretMissionUpdateEvent { Audience = Audience.To(sab.Id), MissionId = m.Definition.Id, State = m.State, RewardNote = note });
            }
        }

        public void Disable()
        {
            Enabled = false;
            foreach (var m in _missions)
                if (m.State == SecretMissionState.Pending || m.State == SecretMissionState.Active) m.State = SecretMissionState.Void;
        }

        private void Set(SecretMissionRuntime m, SecretMissionState s, string note)
        {
            m.State = s;
            var sab = _players.Saboteur;
            if (sab != null) _emit(new SecretMissionUpdateEvent { Audience = Audience.To(sab.Id), MissionId = m.Definition.Id, State = s, RewardNote = note });
        }
    }
}
