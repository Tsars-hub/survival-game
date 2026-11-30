using System.Collections.Generic;
using DeadAlive.Core;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Turns placed settlements into streets, lots, flatten rects and fields:
    /// City/Town = road-aligned street grid, Hamlet = ribbon along roads, Farm = yard cluster + fields,
    /// Industrial = graded yard with a hall grid, Remote = single lot. Lots never overlap each other, roads or water.
    /// </summary>
    public sealed class SettlementLayouter
    {
        private struct Obb { public float2 c, h; public float yaw; }

        private readonly LayoutGrid _g;
        private readonly HydrologyResult _h;
        private readonly WorldLayout _layout;
        private readonly SettlementDensityProfile _profile;
        private readonly RoadSettings _roads;
        private readonly BuildingPicker _picker;
        private readonly uint _seed;
        private readonly List<Obb> _lots = new List<Obb>();
        private readonly Dictionary<long, List<int>> _lotBuckets = new Dictionary<long, List<int>>();
        private readonly Dictionary<long, List<int2>> _roadBuckets = new Dictionary<long, List<int2>>(); // (road, seg)
        private const float Bucket = 64f;

        public readonly List<string> Warnings = new List<string>();

        public SettlementLayouter(LayoutGrid g, HydrologyResult h, WorldLayout layout, SettlementDensityProfile profile, RoadSettings roads, BuildingPicker picker, uint seed)
        {
            _g = g; _h = h; _layout = layout; _profile = profile; _roads = roads; _picker = picker; _seed = seed;
            for (int r = 0; r < layout.roads.Count; r++) IndexRoad(r);
        }

        public void Run(List<SettlementData> settlements)
        {
            int firstStreet = _layout.roads.Count; // network roads (with crossings) come first and are never modified
            RunLayouts(settlements);
            TrimStreets(firstStreet);
        }

        /// <summary>
        /// Keeps only street sections that serve lots (a lot within <see cref="StreetKeepRadius"/>), so grids don't
        /// sprawl past the built-up area. Runs after all layouts, when the road spatial buckets are no longer needed.
        /// </summary>
        private void TrimStreets(int firstStreet)
        {
            const float StreetKeepRadius = 34f;
            var kept = new List<RoadPath>();
            for (int r = firstStreet; r < _layout.roads.Count; r++)
            {
                var road = _layout.roads[r];
                if (road.cls != RoadClass.Street) { kept.Add(road); continue; }
                int n = road.points.Count;
                var keep = new bool[n];
                for (int i = 0; i < n; i++)
                {
                    float2 p = road.points[i].xz;
                    foreach (long key in BucketKeys(p, StreetKeepRadius))
                    {
                        if (!_lotBuckets.TryGetValue(key, out var list)) continue;
                        foreach (int li in list)
                            if (math.distance(_lots[li].c, p) <= StreetKeepRadius + math.cmax(_lots[li].h)) { keep[i] = true; break; }
                        if (keep[i]) break;
                    }
                }
                // Pad each kept run by one point so streets reach the last lot.
                var padded = (bool[])keep.Clone();
                for (int i = 0; i < n; i++) if (keep[i]) { if (i > 0) padded[i - 1] = true; if (i < n - 1) padded[i + 1] = true; }
                List<float3> run = null;
                for (int i = 0; i <= n; i++)
                {
                    if (i < n && padded[i]) { (run ??= new List<float3>()).Add(road.points[i]); continue; }
                    if (run != null && run.Count >= 3) kept.Add(new RoadPath { cls = road.cls, width = road.width, fromNode = -1, toNode = -1, points = run });
                    run = null;
                }
            }
            _layout.roads.RemoveRange(firstStreet, _layout.roads.Count - firstStreet);
            _layout.roads.AddRange(kept);
        }

        private void RunLayouts(List<SettlementData> settlements)
        {
            foreach (var s in settlements)
            {
                var rng = new DeterministicRandom(StableHash.Combine(_seed, (uint)(s.id + 1) * 2654435761u));
                _profile.TryGet(s.type, out var spec);
                int target = rng.Range(spec.buildings.x, spec.buildings.y + 1);
                switch (s.type)
                {
                    case SettlementType.City:
                    case SettlementType.Town: LayoutGridTown(s, spec, target, ref rng); break;
                    case SettlementType.RuralHamlet: LayoutRibbon(s, target, ref rng); break;
                    case SettlementType.Farm: LayoutFarm(s, target, ref rng); break;
                    case SettlementType.Industrial: LayoutIndustrial(s, target, ref rng); break;
                    default: LayoutRemote(s, target, ref rng); break;
                }
                FinalizeSettlement(s, spec, ref rng);
            }
        }

        #region Types
        private void LayoutGridTown(SettlementData s, SettlementTypeSpec spec, int target, ref DeterministicRandom rng)
        {
            bool city = s.type == SettlementType.City;
            float yaw = BaseYaw(s, ref rng);
            s.yaw = yaw;
            float bw = city ? 84f : 76f, bd = city ? 64f : 58f, r = s.radius;
            float2 c = XZ(s);
            var frontages = new List<List<float3>>();
            // Streets along local X (rows) and local Z (columns), clipped to the circle and split at water.
            for (int j = -(int)(r / bd); j <= (int)(r / bd); j++)
            {
                float z = j * bd; float ext = math.sqrt(math.max(0f, r * r - z * z)) - 10f;
                if (ext < 40f) continue;
                AddStreet(Local(c, yaw, -ext, z), Local(c, yaw, ext, z), s, frontages);
            }
            for (int i = -(int)(r / bw); i <= (int)(r / bw); i++)
            {
                float x = i * bw; float ext = math.sqrt(math.max(0f, r * r - x * x)) - 10f;
                if (ext < 40f) continue;
                AddStreet(Local(c, yaw, x, -ext), Local(c, yaw, x, ext), s, frontages);
            }
            AddExternalFrontages(s, frontages);
            PlaceAlongFrontages(s, frontages, target, ref rng, d =>
            {
                float t = d / r;
                if (city)
                {
                    if (t < 0.28f) return BuildingZone.Commercial | BuildingZone.Apartment;
                    if (t < 0.5f) return BuildingZone.Residential | BuildingZone.Apartment | BuildingZone.Commercial;
                    if (t < 0.82f) return BuildingZone.Residential;
                    return BuildingZone.Residential | BuildingZone.Outskirts;
                }
                if (t < 0.25f) return BuildingZone.Commercial | BuildingZone.Residential;
                if (t < 0.8f) return BuildingZone.Residential;
                return BuildingZone.Residential | BuildingZone.Outskirts;
            });
        }

        private void LayoutRibbon(SettlementData s, int target, ref DeterministicRandom rng)
        {
            float yaw = BaseYaw(s, ref rng);
            s.yaw = yaw;
            float2 c = XZ(s);
            var frontages = new List<List<float3>>();
            // Spur continuing through the centre away from the arrival road.
            AddStreet(Local(c, yaw, 0f, -s.radius * 0.9f), c, s, frontages);
            AddExternalFrontages(s, frontages);
            PlaceAlongFrontages(s, frontages, target, ref rng, d => d < s.radius * 0.7f ? BuildingZone.Residential : BuildingZone.Residential | BuildingZone.Outskirts);
        }

        private void LayoutFarm(SettlementData s, int target, ref DeterministicRandom rng)
        {
            float yaw = BaseYaw(s, ref rng);
            s.yaw = yaw;
            float2 c = XZ(s);
            float yardH = AvgHeight(c, 20f);
            _layout.flattenRects.Add(new FlattenRect { center = c, halfExtents = new float2(26f, 26f), yaw = yaw, height = yardH, falloff = 10f });
            int placed = 0;
            // Farmhouse faces the arrival road (local +Z towards the entrance).
            for (int k = 0; k < 24 && placed < target; k++)
            {
                float ang = k == 0 ? 0f : rng.Range(0f, 360f);
                float dist = k == 0 ? 14f : rng.Range(16f, 34f);
                float2 p = c + Rot(new float2(0f, dist), yaw + ang);
                float faceYaw = k == 0 ? yaw : Yaw(c - p);
                var zone = BuildingZone.Farm;
                if (TryPlaceLot(s, p, faceYaw, zone, new Vector2(18f, 18f), ref rng, true)) placed++;
            }
            // Fields around the yard.
            int fields = rng.Range(2, 7);
            for (int k = 0, tries = 0; k < fields && tries < 30; tries++)
            {
                float ang = rng.Range(0f, 360f), dist = rng.Range(70f, 150f);
                float2 p = c + Rot(new float2(0f, dist), ang);
                var half = new float2(rng.Range(30f, 60f), rng.Range(20f, 40f));
                var o = new Obb { c = p, h = half + 3f, yaw = yaw + rng.Range(-10f, 10f) };
                if (!LotFree(o) || !RoadsClear(o, 1f) || !WaterClear(o) || Relief(o) > 10f) continue;
                s.fields.Add(new FieldRect { center = p, halfExtents = half, yaw = o.yaw });
                AddLotObb(o);
                k++;
            }
        }

        private void LayoutIndustrial(SettlementData s, int target, ref DeterministicRandom rng)
        {
            float yaw = BaseYaw(s, ref rng);
            s.yaw = yaw;
            float2 c = XZ(s);
            float2 yardHalf = new float2(s.radius * 0.8f, s.radius * 0.6f);
            float yardH = AvgHeight(c, s.radius * 0.6f);
            _layout.flattenRects.Add(new FlattenRect { center = c, halfExtents = yardHalf, yaw = yaw, height = yardH, falloff = 18f });
            var frontages = new List<List<float3>>();
            AddStreet(Local(c, yaw, -yardHalf.x, 0f), Local(c, yaw, yardHalf.x, 0f), s, frontages, yardH);
            AddExternalFrontages(s, frontages);
            PlaceAlongFrontages(s, frontages, target, ref rng, d => BuildingZone.Industrial, yardH);
        }

        private void LayoutRemote(SettlementData s, int target, ref DeterministicRandom rng)
        {
            float yaw = BaseYaw(s, ref rng);
            s.yaw = yaw;
            float2 c = XZ(s);
            int placed = 0;
            for (int k = 0; k < 12 && placed < target; k++)
            {
                float2 p = k == 0 ? c : c + Rot(new float2(0f, rng.Range(10f, 20f)), rng.Range(0f, 360f));
                if (TryPlaceLot(s, p, k == 0 ? yaw : Yaw(c - p), BuildingZone.Remote, new Vector2(16f, 14f), ref rng, true)) placed++;
            }
        }
        #endregion

        #region Streets & frontage
        private void AddStreet(float2 a, float2 b, SettlementData s, List<List<float3>> frontages, float? fixedY = null)
        {
            float len = math.distance(a, b);
            int n = math.max(2, (int)math.ceil(len / 8f) + 1);
            var run = new List<float3>();
            void Flush()
            {
                if (run.Count >= 4)
                {
                    var road = new RoadPath { cls = RoadClass.Street, width = _roads.street.width };
                    var ys = new float[run.Count];
                    for (int i = 0; i < run.Count; i++) ys[i] = run[i].y;
                    SmoothAndGrade(ys, _roads.street.maxGrade);
                    for (int i = 0; i < run.Count; i++) road.points.Add(new float3(run[i].x, ys[i], run[i].z));
                    _layout.roads.Add(road);
                    IndexRoad(_layout.roads.Count - 1);
                    frontages.Add(road.points);
                }
                run = new List<float3>();
            }
            for (int i = 0; i < n; i++)
            {
                float2 p = math.lerp(a, b, i / (float)(n - 1));
                if (IsWetNear(p, 10f) || TooCloseToForeignRoad(p, 9f)) { Flush(); continue; }
                float y = fixedY ?? math.max(_g.SampleHeight(p), _g.SeaLevel + 1f);
                run.Add(new float3(p.x, y, p.y));
            }
            Flush();
        }

        /// <summary>External roads (highways etc.) inside the settlement become frontage too (ribbon development).</summary>
        private void AddExternalFrontages(SettlementData s, List<List<float3>> frontages)
        {
            float2 c = XZ(s);
            foreach (var r in _layout.roads)
            {
                if (r.cls == RoadClass.Street) continue;
                List<float3> run = null;
                foreach (var p in r.points)
                {
                    if (math.distance(p.xz, c) < s.radius) { (run ??= new List<float3>()).Add(p); }
                    else if (run != null) { if (run.Count >= 3) frontages.Add(run); run = null; }
                }
                if (run != null && run.Count >= 3) frontages.Add(run);
            }
        }

        private void PlaceAlongFrontages(SettlementData s, List<List<float3>> frontages, int target, ref DeterministicRandom rng, System.Func<float, BuildingZone> zoneAt, float? fixedY = null)
        {
            float2 c = XZ(s);
            var slots = new List<(float key, float2 p, float2 n, float halfRoad)>();
            foreach (var f in frontages)
            {
                float halfRoad = WidthOfFrontage(f) * 0.5f;
                for (int i = 1; i < f.Count - 1; i++)
                {
                    float2 tan = math.normalizesafe(f[i + 1].xz - f[i - 1].xz);
                    float2 nrm = new float2(-tan.y, tan.x);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float d = math.distance(f[i].xz, c);
                        slots.Add((d + rng.NextFloat() * 12f, f[i].xz, nrm * side, halfRoad));
                    }
                }
            }
            slots.Sort((x, y) => x.key.CompareTo(y.key));
            int placed = 0;
            foreach (var slot in slots)
            {
                if (placed >= target) break;
                float d = math.distance(slot.p, c);
                var zone = zoneAt(d);
                Vector2 maxSize = s.type == SettlementType.Industrial ? new Vector2(40f, 34f) : s.type == SettlementType.City ? new Vector2(30f, 30f) : new Vector2(24f, 22f);
                if (!PickFor(zone, maxSize, ref rng, out var choice)) continue;
                float depth = choice.footprint.y + 6f;
                float2 lotCenter = slot.p + slot.n * (slot.halfRoad + 3f + depth * 0.5f);
                if (math.distance(lotCenter, c) > s.radius) continue;
                float faceYaw = Yaw(-slot.n);
                if (TryPlaceChoice(s, lotCenter, faceYaw, choice, ref rng, fixedY)) placed++;
            }
            if (placed < target * 0.5f && s.type != SettlementType.Remote)
                Warnings.Add($"{s.name} ({s.type}): only {placed}/{target} lots.");
        }

        private float WidthOfFrontage(List<float3> f)
        {
            // Frontage lists are the road point lists themselves; find the owning road for its width.
            foreach (var r in _layout.roads) if (ReferenceEquals(r.points, f)) return r.width;
            foreach (var r in _layout.roads) if (r.points.Count > 0 && f.Count > 0 && r.points.Contains(f[0])) return r.width;
            return 8f;
        }
        #endregion

        #region Lots
        private bool PickFor(BuildingZone zone, Vector2 maxSize, ref DeterministicRandom rng, out BuildingChoice choice)
        {
            if (_picker.TryPick(zone, maxSize, ref rng, out choice)) return true;
            return _picker.TryPick(BuildingZone.Residential, maxSize, ref rng, out choice);
        }

        private bool TryPlaceLot(SettlementData s, float2 p, float yaw, BuildingZone zone, Vector2 maxSize, ref DeterministicRandom rng, bool allowOutsideRadius)
        {
            if (!PickFor(zone, maxSize, ref rng, out var choice)) return false;
            return TryPlaceChoice(s, p, yaw, choice, ref rng, null);
        }

        private bool TryPlaceChoice(SettlementData s, float2 center, float yaw, BuildingChoice choice, ref DeterministicRandom rng, float? fixedY)
        {
            var size = new float2(choice.footprint.x + 4f, choice.footprint.y + 6f);
            var o = new Obb { c = center, h = size * 0.5f, yaw = yaw };
            var test = o; test.h += 1.5f;
            if (!LotFree(test) || !RoadsClear(o, 1.5f) || !WaterClear(test)) return false;
            if (Relief(o) > 8f) return false;
            float h = fixedY ?? AvgHeightObb(o) + 0.15f;
            if (h < _g.SeaLevel + 1.5f) return false;
            AddLotObb(o);
            _layout.flattenRects.Add(new FlattenRect { center = center, halfExtents = o.h + 1f, yaw = yaw, height = h, falloff = 7f });
            int lotIndex = s.lots.Count;
            s.lots.Add(new LotData
            {
                buildingId = choice.id, kind = choice.kind, position = new Vector3(center.x, h, center.y), yaw = yaw,
                size = new Vector2(size.x, size.y), seed = StableHash.Combine(StableHash.Combine(_seed, (uint)(s.id + 1)), (uint)(lotIndex + 1))
            });
            s.zombieBudget += Mathf.RoundToInt(choice.zombieWeight);
            return true;
        }

        private void FinalizeSettlement(SettlementData s, SettlementTypeSpec spec, ref DeterministicRandom rng)
        {
            // Budget from the profile's zombies-per-building range (replaces the raw catalog weights).
            float perBuilding = rng.Range(spec.zombiesPerBuilding.x, spec.zombiesPerBuilding.y);
            s.zombieBudget = Mathf.Max(s.lots.Count > 0 && perBuilding > 0f ? 1 : 0, Mathf.RoundToInt(s.lots.Count * perBuilding));
            // Bounds: centre ± small margin, grown by lots and fields.
            Vector2 mn = new Vector2(s.center.x - 25f, s.center.z - 25f), mx = new Vector2(s.center.x + 25f, s.center.z + 25f);
            foreach (var lot in s.lots)
            {
                float e = Mathf.Max(lot.size.x, lot.size.y) * 0.75f + 5f;
                mn = Vector2.Min(mn, new Vector2(lot.position.x - e, lot.position.z - e));
                mx = Vector2.Max(mx, new Vector2(lot.position.x + e, lot.position.z + e));
            }
            foreach (var f in s.fields)
            {
                float e = math.length(f.halfExtents);
                mn = Vector2.Min(mn, new Vector2(f.center.x - e, f.center.y - e));
                mx = Vector2.Max(mx, new Vector2(f.center.x + e, f.center.y + e));
            }
            s.boundsMin = mn; s.boundsMax = mx;
        }
        #endregion

        #region Validation
        private bool LotFree(Obb o)
        {
            foreach (long key in BucketKeys(o.c, math.length(o.h)))
            {
                if (!_lotBuckets.TryGetValue(key, out var list)) continue;
                foreach (int i in list) if (Overlap(o, _lots[i])) return false;
            }
            return true;
        }

        private void AddLotObb(Obb o)
        {
            int idx = _lots.Count;
            _lots.Add(o);
            foreach (long key in BucketKeys(o.c, math.length(o.h)))
            {
                if (!_lotBuckets.TryGetValue(key, out var list)) _lotBuckets[key] = list = new List<int>();
                list.Add(idx);
            }
        }

        private bool RoadsClear(Obb o, float margin)
        {
            foreach (long key in BucketKeys(o.c, math.length(o.h) + 12f))
            {
                if (!_roadBuckets.TryGetValue(key, out var list)) continue;
                foreach (var rs in list)
                {
                    var road = _layout.roads[rs.x];
                    float3 a = road.points[rs.y], b = road.points[rs.y + 1];
                    float lim = road.width * 0.5f + margin;
                    float2 m = (a.xz + b.xz) * 0.5f;
                    if (TerrainComposer.RectDistance(a.xz, o.c, o.h, o.yaw) < lim || TerrainComposer.RectDistance(b.xz, o.c, o.h, o.yaw) < lim
                        || TerrainComposer.RectDistance(m, o.c, o.h, o.yaw) < lim) return false;
                }
            }
            return true;
        }

        private bool TooCloseToForeignRoad(float2 p, float dist)
        {
            foreach (long key in BucketKeys(p, dist + 12f))
            {
                if (!_roadBuckets.TryGetValue(key, out var list)) continue;
                foreach (var rs in list)
                {
                    var road = _layout.roads[rs.x];
                    if (road.cls == RoadClass.Street) continue;
                    if (TerrainComposer.DistanceToSegment(p, road.points[rs.y].xz, road.points[rs.y + 1].xz, out _) < dist + road.width * 0.5f) return true;
                }
            }
            return false;
        }

        private bool WaterClear(Obb o)
        {
            float r = math.length(o.h);
            if (IsWetNear(o.c, r)) return false;
            return true;
        }

        private bool IsWetNear(float2 p, float radius)
        {
            // Coarse grid (ocean/lake/river cells) around p.
            int2 a = _g.NodeOf(p - radius - _g.Cell * 0.5f), b = _g.NodeOf(p + radius + _g.Cell * 0.5f);
            for (int z = a.y; z <= b.y; z++)
                for (int x = a.x; x <= b.x; x++)
                {
                    int i = _g.Index(x, z);
                    if (!(_h.Ocean[i] || _h.LakeId[i] >= 0)) continue;
                    if (math.distance(_g.NodePos(x, z), p) < radius + _g.Cell * 0.75f) return true;
                }
            // Exact river distance.
            foreach (var rv in _layout.rivers)
                for (int i = 0; i < rv.points.Count - 1; i += 1)
                {
                    float2 q = rv.points[i];
                    if (math.abs(q.x - p.x) > radius + 60f || math.abs(q.y - p.y) > radius + 60f) { i += 4; continue; }
                    float d = TerrainComposer.DistanceToSegment(p, rv.points[i], rv.points[i + 1], out _);
                    float half = rv.width[i] * 0.5f;
                    if (d < radius + half + math.max(4f, half * 1.6f) + 2f) return true;
                }
            return false;
        }

        private float Relief(Obb o)
        {
            float mn = float.MaxValue, mx = float.MinValue;
            foreach (var p in Corners(o, true)) { float h = _g.SampleHeight(p); mn = math.min(mn, h); mx = math.max(mx, h); }
            return mx - mn;
        }

        private float AvgHeightObb(Obb o)
        {
            float sum = 0f; int n = 0;
            foreach (var p in Corners(o, true)) { sum += _g.SampleHeight(p); n++; }
            return sum / n;
        }

        private float AvgHeight(float2 c, float r)
        {
            float sum = _g.SampleHeight(c); int n = 1;
            for (int i = 0; i < 8; i++) { float a = i * math.PI / 4f; sum += _g.SampleHeight(c + new float2(math.cos(a), math.sin(a)) * r); n++; }
            return sum / n;
        }

        private static IEnumerable<float2> Corners(Obb o, bool withCenter)
        {
            if (withCenter) yield return o.c;
            yield return o.c + Rot(new float2(-o.h.x, -o.h.y), o.yaw);
            yield return o.c + Rot(new float2(o.h.x, -o.h.y), o.yaw);
            yield return o.c + Rot(new float2(o.h.x, o.h.y), o.yaw);
            yield return o.c + Rot(new float2(-o.h.x, o.h.y), o.yaw);
        }

        private static bool Overlap(Obb a, Obb b)
        {
            if (math.distance(a.c, b.c) > math.length(a.h) + math.length(b.h)) return false;
            float2 ax = Rot(new float2(1, 0), a.yaw), az = Rot(new float2(0, 1), a.yaw);
            float2 bx = Rot(new float2(1, 0), b.yaw), bz = Rot(new float2(0, 1), b.yaw);
            float2 d = b.c - a.c;
            foreach (var axis in new[] { ax, az, bx, bz })
            {
                float ra = a.h.x * math.abs(math.dot(ax, axis)) + a.h.y * math.abs(math.dot(az, axis));
                float rb = b.h.x * math.abs(math.dot(bx, axis)) + b.h.y * math.abs(math.dot(bz, axis));
                if (math.abs(math.dot(d, axis)) > ra + rb) return false;
            }
            return true;
        }
        #endregion

        #region Helpers
        private void IndexRoad(int r)
        {
            var pts = _layout.roads[r].points;
            for (int i = 0; i < pts.Count - 1; i++)
            {
                long key = Key(math.lerp(pts[i].xz, pts[i + 1].xz, 0.5f));
                if (!_roadBuckets.TryGetValue(key, out var list)) _roadBuckets[key] = list = new List<int2>();
                list.Add(new int2(r, i));
            }
        }

        private static long Key(float2 p) => ((long)math.floor(p.x / Bucket) << 32) ^ (uint)(int)math.floor(p.y / Bucket);

        private static IEnumerable<long> BucketKeys(float2 c, float r)
        {
            int x0 = (int)math.floor((c.x - r) / Bucket), x1 = (int)math.floor((c.x + r) / Bucket);
            int z0 = (int)math.floor((c.y - r) / Bucket), z1 = (int)math.floor((c.y + r) / Bucket);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    yield return ((long)x << 32) ^ (uint)z;
        }

        private float BaseYaw(SettlementData s, ref DeterministicRandom rng)
        {
            if (s.entrances.Count > 0)
            {
                var e = s.entrances[0];
                return Yaw(new float2(e.x - s.center.x, e.y - s.center.z));
            }
            return rng.Range(0f, 360f);
        }

        private static float2 XZ(SettlementData s) => new float2(s.center.x, s.center.z);
        /// <summary>Unity yaw (degrees) whose forward (+Z) points along dir.</summary>
        private static float Yaw(float2 dir) => math.degrees(math.atan2(dir.x, dir.y));
        /// <summary>Rotate a local XZ vector by Unity yaw.</summary>
        private static float2 Rot(float2 v, float yawDeg)
        {
            math.sincos(math.radians(yawDeg), out float s, out float c);
            return new float2(v.x * c + v.y * s, -v.x * s + v.y * c);
        }
        private static float2 Local(float2 origin, float yaw, float x, float z) => origin + Rot(new float2(x, z), yaw);

        private static void SmoothAndGrade(float[] y, float maxGrade)
        {
            int n = y.Length;
            var tmp = new float[n];
            for (int i = 0; i < n; i++)
            {
                float sum = 0f; int c = 0;
                for (int k = -2; k <= 2; k++) { int j = math.clamp(i + k, 0, n - 1); sum += y[j]; c++; }
                tmp[i] = sum / c;
            }
            float step = maxGrade * 8f;
            for (int it = 0; it < 3; it++)
            {
                for (int i = 1; i < n; i++) tmp[i] = math.clamp(tmp[i], tmp[i - 1] - step, tmp[i - 1] + step);
                for (int i = n - 2; i >= 0; i--) tmp[i] = math.clamp(tmp[i], tmp[i + 1] - step, tmp[i + 1] + step);
            }
            System.Array.Copy(tmp, y, n);
        }
        #endregion
    }
}
