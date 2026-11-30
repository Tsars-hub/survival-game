using System.Collections.Generic;
using DeadAlive.Core;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Places settlements of every type on the coarse grid by suitability (relief, water, coast, mountains,
    /// type-specific preferences) with per-type spacing. Pure C#, deterministic, worker-thread safe.
    /// </summary>
    public sealed class SiteSelector
    {
        private readonly LayoutGrid _g;
        private readonly HydrologyResult _h;
        private readonly SettlementDensityProfile _profile;
        private readonly WorldGenParams _params;
        private readonly float[] _waterDist;   // meters to nearest river/lake/ocean node
        private readonly float[] _coastDist;   // meters to nearest ocean node
        private readonly List<SettlementData> _placed = new List<SettlementData>();
        private DeterministicRandom _rng;

        public IReadOnlyList<SettlementData> Placed => _placed;
        public readonly List<string> Warnings = new List<string>();

        public SiteSelector(LayoutGrid grid, HydrologyResult hydro, SettlementDensityProfile profile, in WorldGenParams p, uint seed)
        {
            _g = grid; _h = hydro; _profile = profile; _params = p;
            _rng = new DeterministicRandom(StableHash.Combine(seed, 0x51735u));
            _waterDist = DistanceField(i => _h.Ocean[i] || _h.LakeId[i] >= 0 || _h.RiverId[i] >= 0);
            _coastDist = DistanceField(i => _h.Ocean[i]);
        }

        public float WaterDistance(int node) => _waterDist[node];

        public List<SettlementData> Run(NameGenerator names)
        {
            foreach (var spec in _profile.types) PlaceType(spec, names);
            return _placed;
        }

        private void PlaceType(SettlementTypeSpec spec, NameGenerator names)
        {
            int target = _rng.Range(spec.count.x, spec.count.y + 1);
            int placedOfType = 0;
            float relaxRelief = 1f, relaxSpacing = 1f;
            for (int pass = 0; pass < 3 && placedOfType < target; pass++)
            {
                var candidates = new List<(float score, int node, float radius, float height)>();
                int stride = spec.radius.y > 150f ? 3 : 2;
                for (int z = 0; z < _g.N; z += stride)
                    for (int x = 0; x < _g.N; x += stride)
                    {
                        float radius = math.lerp(spec.radius.x, spec.radius.y, Hash01(x, z, (int)spec.type));
                        float score = Score(spec, x, z, radius, relaxRelief, out float h);
                        if (score <= 0f) continue;
                        candidates.Add((score + _rng.NextFloat() * 0.15f, _g.Index(x, z), radius, h));
                    }
                candidates.Sort((a, b) => a.score != b.score ? b.score.CompareTo(a.score) : a.node.CompareTo(b.node));

                foreach (var c in candidates)
                {
                    if (placedOfType >= target) break;
                    float2 pos = _g.NodePos(c.node);
                    if (!SpacingOk(pos, c.radius, spec.spacing * relaxSpacing)) continue;
                    var s = new SettlementData
                    {
                        id = _placed.Count,
                        name = names.Next(spec.type),
                        type = spec.type,
                        center = new Vector3(pos.x, c.height, pos.y),
                        radius = c.radius,
                        lootTier = _rng.Range(spec.lootTier.x, spec.lootTier.y + 1),
                        boundsMin = new Vector2(pos.x - c.radius, pos.y - c.radius),
                        boundsMax = new Vector2(pos.x + c.radius, pos.y + c.radius),
                    };
                    _placed.Add(s);
                    placedOfType++;
                }
                relaxRelief *= 1.4f; relaxSpacing *= 0.75f;
            }
            if (placedOfType < spec.count.x)
                Warnings.Add($"{spec.type}: placed {placedOfType}/{spec.count.x} minimum (constraints relaxed twice).");
        }

        private bool SpacingOk(float2 pos, float radius, float spacing)
        {
            foreach (var o in _placed)
            {
                float d = math.distance(pos, new float2(o.center.x, o.center.z));
                if (d < radius + o.radius + math.min(spacing, SpacingOf(o.type))) return false;
            }
            return true;
        }

        private float SpacingOf(SettlementType t) => _profile.TryGet(t, out var s) ? s.spacing : 200f;

        /// <summary>0 = unusable. Higher is better.</summary>
        private float Score(in SettlementTypeSpec spec, int x, int z, float radius, float relaxRelief, out float avgHeight)
        {
            avgHeight = 0f;
            float2 c = _g.NodePos(x, z);
            float half = _g.Half;
            if (math.abs(c.x) > half - _profile.edgeMargin || math.abs(c.y) > half - _profile.edgeMargin) return 0f;
            int ci = _g.Index(x, z);
            if (_h.Ocean[ci] || _h.LakeId[ci] >= 0 || _h.RiverId[ci] >= 0) return 0f;
            if (_waterDist[ci] < math.min(radius * 0.45f, 120f)) return 0f;

            // Relief + wetness over the footprint (rings at 0, 0.5r, r).
            float min = float.MaxValue, max = float.MinValue, sum = 0f; int n = 0;
            float mountain = 0f;
            bool riverAllowed = spec.type == SettlementType.City || spec.type == SettlementType.Town;
            for (int ring = 0; ring <= 2; ring++)
            {
                float r = radius * ring * 0.5f;
                int count = ring == 0 ? 1 : 10;
                for (int i = 0; i < count; i++)
                {
                    float a = i * math.PI * 2f / count;
                    float2 p = c + new float2(math.cos(a), math.sin(a)) * r;
                    int2 nd = _g.NodeOf(p);
                    int ni = _g.Index(nd.x, nd.y);
                    bool wet = _h.Ocean[ni] || _h.LakeId[ni] >= 0 || _h.RiverId[ni] >= 0;
                    if (wet && (!riverAllowed || _h.Ocean[ni] || _h.LakeId[ni] >= 0 || ring * 0.5f < _profile.riverCoreFraction)) return 0f;
                    float h = _g.SampleHeight(p);
                    if (h < _params.seaLevel + _profile.minAboveWater) return 0f;
                    min = math.min(min, h); max = math.max(max, h); sum += h; n++;
                    mountain = math.max(mountain, _g.Mountain[ni]);
                }
            }
            avgHeight = sum / n;
            float relief = max - min;
            float maxRelief = spec.maxRelief * relaxRelief;
            if (relief > maxRelief) return 0f;
            float rel = avgHeight - _params.seaLevel;

            float flat = 1f - relief / maxRelief;           // 0..1
            float coast = math.saturate(_coastDist[ci] / 1500f);
            float water = _waterDist[ci];
            float moist = WorldNoise.Moisture(_params, c.x, c.y);
            float score;
            switch (spec.type)
            {
                case SettlementType.City:
                    if (mountain > 0.15f || rel > 160f) return 0f;
                    score = flat * 2f + coast * 0.6f + RiverBonus(water, 150f, 700f) * 0.8f + (1f - math.length(c) / half) * 0.4f;
                    break;
                case SettlementType.Town:
                    if (mountain > 0.25f || rel > 200f) return 0f;
                    score = flat * 1.6f + coast * 0.3f + RiverBonus(water, 120f, 600f) * 0.7f;
                    break;
                case SettlementType.Industrial:
                    if (mountain > 0.2f || rel > 180f) return 0f;
                    score = flat * 2f + NearType(c, SettlementType.City, SettlementType.Town, 700f, 2000f) * 1.2f + RiverBonus(water, 120f, 500f) * 0.3f;
                    break;
                case SettlementType.RuralHamlet:
                    if (mountain > 0.4f || rel > 260f) return 0f;
                    score = flat + RiverBonus(water, 100f, 500f) * 0.4f + 0.3f;
                    break;
                case SettlementType.Farm:
                    if (mountain > 0.2f || rel > 170f) return 0f;
                    score = flat * 1.5f + (1f - math.abs(moist - 0.42f) * 2.5f) * 0.6f + NearType(c, SettlementType.Town, SettlementType.RuralHamlet, 400f, 1800f) * 0.5f;
                    break;
                default: // Remote
                    score = 0.4f + flat * 0.3f + math.saturate(rel / 250f) * 0.5f + (moist > 0.47f ? 0.3f : 0f) + mountain * 0.3f;
                    break;
            }
            return math.max(0.001f, score);
        }

        private static float RiverBonus(float waterDist, float near, float far) =>
            waterDist < near ? 0f : waterDist > far ? 0f : 1f - math.abs((waterDist - near) / (far - near) * 2f - 1f) * 0.6f;

        private float NearType(float2 p, SettlementType a, SettlementType b, float near, float far)
        {
            float best = float.MaxValue;
            foreach (var s in _placed)
                if (s.type == a || s.type == b) best = math.min(best, math.distance(p, new float2(s.center.x, s.center.z)) - s.radius);
            if (best == float.MaxValue) return 0f;
            return best < near ? 0f : best > far ? 0.1f : 1f - (best - near) / (far - near) * 0.9f;
        }

        private float Hash01(int x, int z, int salt) => (StableHash.Combine(x * 73856093, z * 19349663, salt) & 0xFFFF) / 65535f;

        /// <summary>Approximate Euclidean distance (m) to the nearest node matching <paramref name="isSource"/> (chamfer 3-4).</summary>
        private float[] DistanceField(System.Func<int, bool> isSource)
        {
            int n = _g.N, count = n * n;
            var d = new float[count];
            const float inf = 1e9f;
            for (int i = 0; i < count; i++) d[i] = isSource(i) ? 0f : inf;
            float a = _g.Cell, b = _g.Cell * 1.41421356f;
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x; float v = d[i];
                    if (x > 0) v = math.min(v, d[i - 1] + a);
                    if (z > 0) v = math.min(v, d[i - n] + a);
                    if (x > 0 && z > 0) v = math.min(v, d[i - n - 1] + b);
                    if (x < n - 1 && z > 0) v = math.min(v, d[i - n + 1] + b);
                    d[i] = v;
                }
            for (int z = n - 1; z >= 0; z--)
                for (int x = n - 1; x >= 0; x--)
                {
                    int i = z * n + x; float v = d[i];
                    if (x < n - 1) v = math.min(v, d[i + 1] + a);
                    if (z < n - 1) v = math.min(v, d[i + n] + a);
                    if (x < n - 1 && z < n - 1) v = math.min(v, d[i + n + 1] + b);
                    if (x > 0 && z < n - 1) v = math.min(v, d[i + n - 1] + b);
                    d[i] = v;
                }
            return d;
        }
    }
}
