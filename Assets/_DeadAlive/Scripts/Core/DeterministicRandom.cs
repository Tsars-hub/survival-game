using UnityEngine;

namespace DeadAlive.Core
{
    /// <summary>Small, fast, deterministic xorshift RNG. Same seed => same sequence on every machine.</summary>
    public struct DeterministicRandom
    {
        private uint _state;

        public DeterministicRandom(uint seed) { _state = seed == 0 ? 0x9E3779B9u : seed; }
        public DeterministicRandom(int seed) : this((uint)seed) { }

        public uint NextUInt()
        {
            uint x = _state;
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            _state = x;
            return x;
        }

        /// <summary>[0,1)</summary>
        public float NextFloat() => (NextUInt() >> 8) * (1f / 16777216f);
        public float Range(float min, float max) => min + (max - min) * NextFloat();
        /// <summary>[min, maxExclusive)</summary>
        public int Range(int min, int maxExclusive) => maxExclusive <= min ? min : min + (int)(NextUInt() % (uint)(maxExclusive - min));
        public bool Chance(float p) => NextFloat() < p;
        public Vector2 InsideUnitCircle()
        {
            float a = NextFloat() * Mathf.PI * 2f, r = Mathf.Sqrt(NextFloat());
            return new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
        }
    }

    public static class StableHash
    {
        /// <summary>FNV-1a string hash, stable across runs/platforms (unlike string.GetHashCode).</summary>
        public static uint Fnv1a(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                if (s != null) foreach (char c in s) { h ^= c; h *= 16777619; }
                return h;
            }
        }

        public static uint Combine(uint a, uint b)
        {
            unchecked
            {
                uint h = a ^ (b + 0x9E3779B9u + (a << 6) + (a >> 2));
                h ^= h >> 16; h *= 0x7feb352d; h ^= h >> 15; h *= 0x846ca68b; h ^= h >> 16;
                return h;
            }
        }

        public static uint Combine(int a, int b, int c) => Combine(Combine((uint)a, (uint)b), (uint)c);
    }
}
