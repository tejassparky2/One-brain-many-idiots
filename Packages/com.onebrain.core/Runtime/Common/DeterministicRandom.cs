using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    /// <summary>
    /// SplitMix64 generator. Used instead of System.Random so that seeded gameplay decisions
    /// (roles, channel assignment, missions, evidence traces) are reproducible on every runtime
    /// (Mono, IL2CPP, CoreCLR). Server-only: seeds must never be replicated to clients.
    /// </summary>
    public sealed class DeterministicRandom
    {
        private ulong _state;

        public DeterministicRandom(ulong seed) { _state = seed; }

        public ulong NextULong()
        {
            unchecked
            {
                _state += 0x9E3779B97F4A7C15UL;
                ulong z = _state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        /// <summary>Uniform integer in [0, maxExclusive).</summary>
        public int NextInt(int maxExclusive)
        {
            if (maxExclusive <= 0) throw new ArgumentOutOfRangeException(nameof(maxExclusive));
            // Rejection sampling avoids modulo bias.
            ulong bound = (ulong)maxExclusive;
            ulong limit = ulong.MaxValue - (ulong.MaxValue % bound);
            ulong r;
            do { r = NextULong(); } while (r >= limit);
            return (int)(r % bound);
        }

        /// <summary>Uniform double in [0, 1).</summary>
        public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

        public void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = NextInt(i + 1);
                T tmp = list[i];
                list[i] = list[j];
                list[j] = tmp;
            }
        }

        /// <summary>Derives an independent child stream so subsystems do not perturb each other's sequences.</summary>
        public DeterministicRandom Fork(ulong salt) => new DeterministicRandom(NextULong() ^ (salt * 0xD1B54A32D192ED03UL));
    }
}
