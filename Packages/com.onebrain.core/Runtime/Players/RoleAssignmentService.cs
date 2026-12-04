using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    /// <summary>
    /// Remembers who was Saboteur in recent matches of the same room so selection can be
    /// balanced without becoming a predictable rotation.
    /// </summary>
    [Serializable]
    public sealed class RoleHistory
    {
        public const int WindowSize = 3;
        /// <summary>Most recent match last. Each entry is that match's Saboteur.</summary>
        public readonly List<PlayerId> RecentSaboteurs = new List<PlayerId>();

        public void Record(PlayerId saboteur)
        {
            RecentSaboteurs.Add(saboteur);
            while (RecentSaboteurs.Count > WindowSize) RecentSaboteurs.RemoveAt(0);
        }
    }

    public static class RoleAssignmentService
    {
        public const int MinPlayers = 4;
        public const int MaxPlayers = 6;

        /// <summary>
        /// Weighted selection: weight = 1 / (1 + times in window), halved again for last match's
        /// Saboteur. No weight is ever zero, so a repeat is always possible and the sequence
        /// cannot be predicted, but streaks are rare.
        /// </summary>
        public static PlayerId PickSaboteur(IReadOnlyList<PlayerId> players, RoleHistory history, DeterministicRandom rng)
        {
            if (players == null || players.Count == 0) throw new ArgumentException("No players.");
            var weights = new double[players.Count];
            double total = 0;
            for (int i = 0; i < players.Count; i++)
            {
                int recent = 0;
                if (history != null) foreach (var p in history.RecentSaboteurs) if (p == players[i]) recent++;
                double w = 1.0 / (1 + recent);
                if (history != null && history.RecentSaboteurs.Count > 0 && history.RecentSaboteurs[history.RecentSaboteurs.Count - 1] == players[i])
                    w *= 0.5;
                weights[i] = w;
                total += w;
            }
            double roll = rng.NextDouble() * total;
            for (int i = 0; i < players.Count; i++)
            {
                roll -= weights[i];
                if (roll < 0) return players[i];
            }
            return players[players.Count - 1];
        }

        /// <summary>
        /// 4 players: one limb each, Head and Torso on automatic assistance.
        /// 5 players: one limb each, fifth player drives Head + Torso together.
        /// 6 players: one channel each.
        /// Which player gets which slot is shuffled.
        /// </summary>
        public static Dictionary<PlayerId, List<BodyChannel>> AssignChannels(IReadOnlyList<PlayerId> players, DeterministicRandom rng)
        {
            if (players.Count < MinPlayers || players.Count > MaxPlayers)
                throw new ArgumentException("Social deduction mode supports " + MinPlayers + "-" + MaxPlayers + " players, got " + players.Count);

            var slots = new List<List<BodyChannel>>();
            foreach (var limb in BodyChannels.Limbs) slots.Add(new List<BodyChannel> { limb });
            if (players.Count == 5) slots.Add(new List<BodyChannel> { BodyChannel.Head, BodyChannel.Torso });
            if (players.Count == 6)
            {
                slots.Add(new List<BodyChannel> { BodyChannel.Head });
                slots.Add(new List<BodyChannel> { BodyChannel.Torso });
            }

            var shuffled = new List<PlayerId>(players);
            rng.Shuffle(shuffled);
            var result = new Dictionary<PlayerId, List<BodyChannel>>();
            for (int i = 0; i < shuffled.Count; i++) result[shuffled[i]] = slots[i];
            return result;
        }
    }
}
