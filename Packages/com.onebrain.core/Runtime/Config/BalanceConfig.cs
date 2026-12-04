using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    /// <summary>
    /// Every tunable gameplay number in one place. Values are the master prompt's initial
    /// playtest targets, not validated optima. All times are in seconds of the authoritative
    /// clock and are converted to integer ticks once, so timers never accumulate float error.
    /// Public fields keep it Unity-serializable (wrap in a ScriptableObject on the engine side).
    /// </summary>
    [Serializable]
    public sealed class BalanceConfig
    {
        // Simulation
        public int TickRate = 50;

        // Match flow
        public float LoadingTimeoutSeconds = 30f;
        public float RoleRevealSeconds = 8f;
        public float WarmupSeconds = 20f;
        public float MissionDurationSeconds = 480f;
        public float[] MeetingTimesSeconds = { 150f, 330f };
        public float DiscussionSeconds = 30f;
        public float VotingSeconds = 15f;
        public float ResolutionSeconds = 5f;
        public int MaxVoteChangesPerMeeting = 10;

        // Body Hijack
        public float HijackDurationSeconds = 2.5f;
        public float HijackCooldownSeconds = 40f;
        public int MaxHijackCharges = 2;
        public int StartingHijackCharges = 1;
        public float ChargeRegenSeconds = 90f;
        public float InitialProtectionSeconds = 30f;
        public float TargetProtectionSeconds = 30f;
        public int MaxBonusChargesPerMatch = 1;

        // Secret missions
        public int SecretMissionsPerMatch = 2;
        public float SabotageAttributionWindowSeconds = 1.0f;

        // Evidence
        public double InterferenceTraceChance = 0.6;
        public int TraceMinCandidates = 2;
        public int TraceMaxCandidates = 3;

        // Assistance / anti-griefing
        public float InactivitySeconds = 8f;

        // Connections
        public float ReconnectGraceSeconds = 45f;

        public int ToTicks(float seconds) => (int)Math.Round(seconds * TickRate, MidpointRounding.AwayFromZero);

        public int MissionTicks => ToTicks(MissionDurationSeconds);

        /// <summary>Returns human-readable problems; an empty list means the config is usable.</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (TickRate < 10 || TickRate > 240) errors.Add("TickRate must be between 10 and 240.");
            if (MissionDurationSeconds <= 0) errors.Add("MissionDurationSeconds must be positive.");
            if (HijackDurationSeconds <= 0) errors.Add("HijackDurationSeconds must be positive.");
            if (HijackCooldownSeconds < 0) errors.Add("HijackCooldownSeconds cannot be negative.");
            if (MaxHijackCharges < 1) errors.Add("MaxHijackCharges must be at least 1.");
            if (StartingHijackCharges < 0 || StartingHijackCharges > MaxHijackCharges)
                errors.Add("StartingHijackCharges must be between 0 and MaxHijackCharges.");
            if (ChargeRegenSeconds <= 0) errors.Add("ChargeRegenSeconds must be positive.");
            if (TraceMinCandidates < 2) errors.Add("TraceMinCandidates must be at least 2 or a trace identifies the saboteur outright.");
            if (TraceMaxCandidates < TraceMinCandidates) errors.Add("TraceMaxCandidates must be >= TraceMinCandidates.");
            if (InterferenceTraceChance < 0 || InterferenceTraceChance > 1) errors.Add("InterferenceTraceChance must be in [0,1].");
            if (DiscussionSeconds <= 0 || VotingSeconds <= 0 || ResolutionSeconds <= 0) errors.Add("Meeting stage durations must be positive.");
            if (MeetingTimesSeconds == null) errors.Add("MeetingTimesSeconds cannot be null.");
            else
            {
                float prev = 0f;
                foreach (var t in MeetingTimesSeconds)
                {
                    if (t <= prev) errors.Add("MeetingTimesSeconds must be strictly increasing and positive.");
                    if (t >= MissionDurationSeconds) errors.Add("Every meeting must occur before the mission ends.");
                    prev = t;
                }
            }
            return errors;
        }

        public BalanceConfig Clone()
        {
            var c = (BalanceConfig)MemberwiseClone();
            c.MeetingTimesSeconds = (float[])MeetingTimesSeconds?.Clone();
            return c;
        }
    }
}
