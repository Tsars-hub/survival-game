using Unity.Mathematics;

namespace DeadAlive.World
{
    /// <summary>Per-point surface classification used by the splat job and vegetation masking.</summary>
    public struct SurfaceInfo
    {
        public float asphalt;   // paved road weight 0..1
        public float dirt;      // dirt track weight 0..1
        public float bank;      // river bank / shore weight 0..1
        public float field;     // farm field weight 0..1
        public float lot;       // inside a flattened lot/yard 0..1
        public float waterY;    // water surface at this point (sea level if none)
        public bool blockTrees;
        public bool trail;      // on a footpath (A12)
    }

    /// <summary>
    /// The single source of truth for terrain height in M2. Burst-compatible (used by tile jobs) and callable from
    /// managed code so gameplay queries, vegetation and meshes all agree.
    /// Order: natural noise → river channel carve → lot/yard flatten → road grading.
    /// </summary>
    public static class TerrainComposer
    {
        public static float Height(in WorldGenParams g, in LayoutNative l, float x, float z)
        {
            float h = WorldNoise.NaturalHeight(g, x, z, out _);
            if (!l.IsCreated) return h;
            float2 p = new float2(x, z);

            // Lots / yards: rotated rectangles blended to a fixed height.
            int2 fr = l.RectIdx.RangeAt(x, z);
            for (int k = 0; k < fr.y; k++)
            {
                var f = l.Rects[l.RectIdx.Items[fr.x + k]];
                float d = RectDistance(p, f.center, f.halfExtents, f.yaw);
                if (d > f.falloff) continue;
                h = math.lerp(h, f.height, 1f - math.smoothstep(0f, math.max(0.01f, f.falloff), d));
            }

            // Rivers (after lots so a channel is never buried): U-shaped channel with blended banks.
            int2 rr = l.RiverIdx.RangeAt(x, z);
            for (int k = 0; k < rr.y; k++)
            {
                var s = l.Rivers[l.RiverIdx.Items[rr.x + k]];
                float d = DistanceToSegment(p, s.a, s.b, out float t);
                float half = math.lerp(s.wa, s.wb, t) * 0.5f;
                float bank = math.max(s.minBank, half * s.bankFactor);
                if (d > half + bank) continue;
                float surface = math.lerp(s.sa, s.sb, t), depth = math.lerp(s.da, s.db, t);
                float top = surface + 0.35f;
                float target = d < half
                    ? math.lerp(surface - depth, top, (d / half) * (d / half))
                    : math.lerp(top, h, math.smoothstep(half, half + bank, d));
                h = math.min(h, target);
            }

            // Roads: blend towards the graded centerline (weighted by proximity at junctions).
            int2 ro = l.RoadIdx.RangeAt(x, z);
            float wSum = 0f, ySum = 0f, wMax = 0f;
            for (int k = 0; k < ro.y; k++)
            {
                var s = l.Roads[l.RoadIdx.Items[ro.x + k]];
                if (s.noGrade != 0) continue;
                float d = DistanceToSegment(p, s.a.xz, s.b.xz, out float t);
                float half = s.width * 0.5f + 0.75f;
                if (d > half + s.shoulder) continue;
                float w = 1f - math.smoothstep(half, half + s.shoulder, d);
                if (w <= 0f) continue;
                float y = math.lerp(s.a.y, s.b.y, t) - 0.05f;
                wSum += w; ySum += w * y; wMax = math.max(wMax, w);
            }
            if (wSum > 0f) h = math.lerp(h, ySum / wSum, wMax);
            return h;
        }

        /// <summary>Highest water surface at the point (sea, lake or river), or -1 if none applies.</summary>
        public static float WaterLevel(in LayoutNative l, float x, float z)
        {
            float level = -1f;
            if (!l.IsCreated) return level;
            float2 p = new float2(x, z);
            int2 lr = l.LakeIdx.RangeAt(x, z);
            for (int k = 0; k < lr.y; k++)
            {
                var lake = l.Lakes[l.LakeIdx.Items[lr.x + k]];
                if (p.x < lake.min.x || p.y < lake.min.y || p.x > lake.max.x || p.y > lake.max.y) continue;
                if (PointInPolygon(p, l.LakePoints, lake.start, lake.count)) level = math.max(level, lake.surfaceY);
            }
            int2 rr = l.RiverIdx.RangeAt(x, z);
            for (int k = 0; k < rr.y; k++)
            {
                var s = l.Rivers[l.RiverIdx.Items[rr.x + k]];
                float d = DistanceToSegment(p, s.a, s.b, out float t);
                if (d <= math.lerp(s.wa, s.wb, t) * 0.5f + 0.5f) level = math.max(level, math.lerp(s.sa, s.sb, t));
            }
            return level;
        }

        public static SurfaceInfo Surface(in LayoutNative l, float x, float z, float height)
        {
            var info = new SurfaceInfo { waterY = l.SeaLevel };
            if (!l.IsCreated) { info.blockTrees = height < l.SeaLevel + 1f; return info; }
            float2 p = new float2(x, z);

            int2 ro = l.RoadIdx.RangeAt(x, z);
            for (int k = 0; k < ro.y; k++)
            {
                var s = l.Roads[l.RoadIdx.Items[ro.x + k]];
                float d = DistanceToSegment(p, s.a.xz, s.b.xz, out _);
                float half = s.width * 0.5f;
                if (s.cls == (int)RoadClass.Trail)
                {
                    info.dirt = math.max(info.dirt, (1f - math.smoothstep(half - 0.4f, half + 0.6f, d)) * 0.85f);
                    if (d < half + 1.5f) { info.blockTrees = true; info.trail = true; }
                    continue;
                }
                float w = 1f - math.smoothstep(half - 0.5f, half + 1.25f, d);
                if (s.cls == (int)RoadClass.Dirt) info.dirt = math.max(info.dirt, w);
                else info.asphalt = math.max(info.asphalt, w);
                if (d < half + 4f) info.blockTrees = true;
            }

            int2 rr = l.RiverIdx.RangeAt(x, z);
            for (int k = 0; k < rr.y; k++)
            {
                var s = l.Rivers[l.RiverIdx.Items[rr.x + k]];
                float d = DistanceToSegment(p, s.a, s.b, out float t);
                float half = math.lerp(s.wa, s.wb, t) * 0.5f;
                float bank = math.max(s.minBank, half * s.bankFactor);
                info.bank = math.max(info.bank, 1f - math.smoothstep(half, half + bank + 2f, d));
                if (d < half + bank * 0.6f) info.blockTrees = true;
            }

            float water = WaterLevel(l, x, z);
            info.waterY = math.max(l.SeaLevel, water);
            if (height < info.waterY + 1.5f) info.bank = math.max(info.bank, 1f - math.saturate((height - info.waterY) / 1.5f));
            if (height < info.waterY + 0.5f) info.blockTrees = true;

            int2 fr = l.RectIdx.RangeAt(x, z);
            for (int k = 0; k < fr.y; k++)
            {
                var f = l.Rects[l.RectIdx.Items[fr.x + k]];
                float d = RectDistance(p, f.center, f.halfExtents, f.yaw);
                if (d < f.falloff * 0.5f + 2f) { info.blockTrees = true; info.lot = math.max(info.lot, 1f - math.saturate(d / 2f)); }
            }

            int2 fi = l.FieldIdx.RangeAt(x, z);
            for (int k = 0; k < fi.y; k++)
            {
                var f = l.Fields[l.FieldIdx.Items[fi.x + k]];
                float d = RectDistance(p, f.center, f.halfExtents, f.yaw);
                if (d < 1.5f) { info.field = math.max(info.field, 1f - d / 1.5f); info.blockTrees = true; }
            }
            return info;
        }

        /// <summary>
        /// Canopy density in trees per hectare (pure, deterministic, Burst-compatible):
        /// biome range × cluster noise × forest-edge falloff × (1 − clearings) × tree-line falloff.
        /// Masks (roads, rivers, lots, water) are applied separately via <see cref="Surface"/>.
        /// </summary>
        public static float ForestDensity(in WorldGenParams g, in ForestNative f, float x, float z, float h, BiomeType biome)
        {
            if (!f.IsCreated) return 0f;
            float4 b = f.Biome[(int)biome];
            if (b.y <= 0f) return 0f;
            float2 p = new float2(x, z);
            float cluster = WorldNoise.Fbm(p * f.ClusterFreq + f.OffCluster, 3) * 0.5f + 0.5f;
            float density = math.lerp(b.x, b.y, math.smoothstep(0.3f, 0.62f, cluster));

            if (biome == BiomeType.Forest)
            {
                // Forest biome = moisture above a threshold (see WorldNoise.Classify); thin out over the edge band.
                float rel = h - g.seaLevel;
                float threshold = rel > 120f ? 0.5f : 0.47f;
                float m = WorldNoise.Moisture(g, x, z);
                density *= math.lerp(0.25f, 1f, math.smoothstep(threshold, threshold + f.EdgeBand, m));
            }

            float clearing = WorldNoise.Fbm(p * f.ClearingFreq + f.OffClearing, 2) * 0.5f + 0.5f;
            density *= 1f - math.smoothstep(f.ClearingThreshold, f.ClearingThreshold + 0.05f, clearing);
            density *= 1f - math.smoothstep(b.z - 80f, b.z, h);
            return math.max(0f, density);
        }

        /// <summary>Forest density at a point including biome classification (managed convenience).</summary>
        public static float ForestDensityAt(in WorldGenParams g, in LayoutNative l, in ForestNative f, float x, float z, float h)
            => ForestDensity(g, f, x, z, h, Biome(g, l, x, z, h));

        public static BiomeType Biome(in WorldGenParams g, in LayoutNative l, float x, float z, float h)
        {
            if (l.IsCreated)
            {
                float water = WaterLevel(l, x, z);
                if (water > h && water > g.seaLevel) return BiomeType.Lake;
            }
            return WorldNoise.Classify(g, x, z, h);
        }

        #region Geometry helpers
        public static float DistanceToSegment(float2 p, float2 a, float2 b, out float t)
        {
            float2 ab = b - a;
            t = math.saturate(math.dot(p - a, ab) / math.max(math.lengthsq(ab), 1e-4f));
            return math.distance(p, a + ab * t);
        }

        /// <summary>Distance from p to a rotated rectangle (0 inside). Yaw in degrees, clockwise like Unity's Y rotation.</summary>
        public static float RectDistance(float2 p, float2 center, float2 halfExtents, float yawDeg)
        {
            float2 d = p - center;
            math.sincos(math.radians(yawDeg), out float s, out float c);
            // Inverse of Unity's yaw rotation: local = R(-yaw) * d  (x' = x cos - z sin ... for Y-rotation)
            float lx = d.x * c - d.y * s;
            float lz = d.x * s + d.y * c;
            float2 q = math.max(math.abs(new float2(lx, lz)) - halfExtents, 0f);
            return math.length(q);
        }

        public static bool PointInPolygon(float2 p, in Unity.Collections.NativeArray<float2> pts, int start, int count)
        {
            bool inside = false;
            for (int i = 0, j = count - 1; i < count; j = i++)
            {
                float2 a = pts[start + i], b = pts[start + j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y + 1e-9f) + a.x) inside = !inside;
            }
            return inside;
        }
        #endregion
    }
}
