using Unity.Collections;
using Unity.Mathematics;

namespace DeadAlive.World
{
    /// <summary>
    /// Pure, deterministic terrain functions. Burst-compatible (used by jobs) and callable from managed code
    /// (spawn queries, settlement planning) so every system agrees on the same terrain.
    /// </summary>
    public static class WorldNoise
    {
        public static float Fbm(float2 p, int octaves)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += noise.snoise(p) * amp;
                norm += amp;
                p = p * 2.03f + new float2(17.1f, -9.3f);
                amp *= 0.5f;
            }
            return sum / norm; // ~[-1,1]
        }

        public static float Ridged(float2 p, int octaves)
        {
            float sum = 0f, amp = 0.5f, norm = 0f, prev = 1f;
            for (int i = 0; i < octaves; i++)
            {
                float n = 1f - math.abs(noise.snoise(p));
                n *= n;
                sum += n * amp * prev;
                norm += amp;
                prev = math.saturate(n * 1.2f);
                p = p * 2.07f + new float2(-31.7f, 12.9f);
                amp *= 0.5f;
            }
            return sum / norm; // ~[0,1]
        }

        /// <summary>Natural terrain height in meters (without flatten zones).</summary>
        public static float NaturalHeight(in WorldGenParams g, float x, float z, out float mountainMask)
        {
            float2 p = new float2(x, z);
            float2 warp = new float2(Fbm(p * g.warpFreq + g.offWarpA, 3), Fbm(p * g.warpFreq + g.offWarpB, 3)) * g.warpAmp;
            float2 q = p + warp;

            float continent = Fbm(q * g.continentFreq + g.offContinent, 4);
            float h = g.seaLevel + 18f + continent * g.continentAmp;

            float hills = Fbm(q * g.hillFreq + g.offHill, 4);
            h += (hills * 0.5f + 0.5f) * g.hillAmp * math.smoothstep(-0.4f, 0.3f, continent);

            mountainMask = math.smoothstep(g.mtnThreshold - 0.12f, g.mtnThreshold + 0.18f, Fbm(q * g.mtnMaskFreq + g.offMtnMask, 3));
            h += Ridged(q * g.mtnFreq + g.offMtn, 5) * g.mtnAmp * mountainMask;

            // Lakes: carve inland depressions below sea level (filled by the global water plane).
            if (g.legacyLakes != 0)
            {
                float lake = Fbm(q * g.lakeFreq + g.offLake, 2) * 0.5f + 0.5f;
                float lakeT = math.smoothstep(g.lakeThreshold, g.lakeThreshold + 0.12f, lake) * (1f - mountainMask);
                h = math.lerp(h, g.seaLevel - 7f, lakeT);
            }

            h += Fbm(p * g.detailFreq + g.offDetail, 2) * g.detailAmp;

            // Coast: land falls into the ocean towards the world edges (natural world boundary).
            float half = g.worldSize * 0.5f;
            float edgeDist = half - math.max(math.abs(x), math.abs(z));
            float coastNoise = Fbm(p * (1f / 900f) + g.offLake * 0.37f, 2) * 0.35f * g.coastWidth;
            float edge = math.smoothstep(0f, 1f, math.saturate((edgeDist - 120f + coastNoise) / g.coastWidth));
            h = math.lerp(g.seaLevel - 30f, h, edge);

            return math.clamp(h, 0f, g.maxHeight - 1f);
        }

        public static float Height(in WorldGenParams g, in NativeArray<FlattenZone> zones, float x, float z)
        {
            float h = NaturalHeight(g, x, z, out _);
            if (zones.IsCreated)
            {
                float2 p = new float2(x, z);
                for (int i = 0; i < zones.Length; i++)
                {
                    var zn = zones[i];
                    float d = math.distance(p, zn.center);
                    float t = 1f - math.smoothstep(zn.radius, zn.radius + zn.falloff, d);
                    h = math.lerp(h, zn.height, t);
                }
            }
            return h;
        }

        public static float Moisture(in WorldGenParams g, float x, float z)
            => Fbm(new float2(x, z) * g.moistFreq + g.offMoist, 3) * 0.5f + 0.5f;

        public static BiomeType Classify(in WorldGenParams g, float x, float z, float h)
        {
            float rel = h - g.seaLevel;
            if (rel < 0f)
            {
                float half = g.worldSize * 0.5f;
                float edgeDist = half - math.max(math.abs(x), math.abs(z));
                return edgeDist < g.coastWidth * 1.3f ? BiomeType.Ocean : BiomeType.Lake;
            }
            if (rel < 3f) return BiomeType.Beach;
            if (rel > 260f) return BiomeType.Mountains;
            float m = Moisture(g, x, z);
            if (m > 0.64f && rel < 22f) return BiomeType.Swamp;
            if (rel > 120f) return m > 0.5f ? BiomeType.Forest : BiomeType.Hills;
            if (m > 0.47f) return BiomeType.Forest;
            return BiomeType.Plains;
        }
    }
}
