using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace DeadAlive.World
{
    public struct RiverSegN
    {
        public float2 a, b;
        public float wa, wb;     // full width
        public float sa, sb;     // surface Y
        public float da, db;     // depth
        public float bankFactor, minBank;
    }

    public struct RoadSegN
    {
        public float3 a, b;      // graded centerline
        public float width;
        public float shoulder;   // terrain blend distance beyond the road edge
        public int cls;          // RoadClass
        public int noGrade;      // 1 on bridges/tunnels: terrain is left untouched
    }

    public struct LakeN
    {
        public float2 min, max;
        public float surfaceY;
        public int start, count; // into LakePoints
    }

    /// <summary>Uniform bucket grid: each bucket lists the items whose (inflated) AABB overlaps it.</summary>
    public struct SpatialBuckets : IDisposable
    {
        [ReadOnly] public NativeArray<int2> Ranges;
        [ReadOnly] public NativeArray<int> Items;
        public float Half, BucketSize;
        public int B;

        public static SpatialBuckets Build(List<float4> aabbs, float half, float bucketSize, Allocator alloc)
        {
            var sb = new SpatialBuckets { Half = half, BucketSize = bucketSize, B = math.max(1, (int)math.ceil(half * 2f / bucketSize)) };
            int bb = sb.B * sb.B;
            var counts = new int[bb];
            foreach (var r in aabbs) { sb.Cells(r, out int x0, out int z0, out int x1, out int z1); for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) counts[z * sb.B + x]++; }
            var ranges = new int2[bb];
            int total = 0;
            for (int i = 0; i < bb; i++) { ranges[i] = new int2(total, 0); total += counts[i]; }
            var items = new int[math.max(1, total)];
            for (int k = 0; k < aabbs.Count; k++)
            {
                sb.Cells(aabbs[k], out int x0, out int z0, out int x1, out int z1);
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int c = z * sb.B + x;
                        items[ranges[c].x + ranges[c].y] = k;
                        ranges[c].y++;
                    }
            }
            sb.Ranges = new NativeArray<int2>(ranges, alloc);
            sb.Items = new NativeArray<int>(items, alloc);
            return sb;
        }

        private void Cells(float4 r, out int x0, out int z0, out int x1, out int z1)
        {
            x0 = math.clamp((int)math.floor((r.x + Half) / BucketSize), 0, B - 1);
            z0 = math.clamp((int)math.floor((r.y + Half) / BucketSize), 0, B - 1);
            x1 = math.clamp((int)math.floor((r.z + Half) / BucketSize), 0, B - 1);
            z1 = math.clamp((int)math.floor((r.w + Half) / BucketSize), 0, B - 1);
        }

        public int2 RangeAt(float x, float z)
        {
            if (!Ranges.IsCreated) return default;
            int bx = (int)math.floor((x + Half) / BucketSize), bz = (int)math.floor((z + Half) / BucketSize);
            if (bx < 0 || bz < 0 || bx >= B || bz >= B) return default;
            return Ranges[bz * B + bx];
        }

        public void Dispose()
        {
            if (Ranges.IsCreated) Ranges.Dispose();
            if (Items.IsCreated) Items.Dispose();
        }
    }

    /// <summary>
    /// Native, read-only view of a <see cref="WorldLayout"/> for Burst jobs and fast main-thread queries.
    /// Built identically on every peer from the same layout.
    /// </summary>
    public struct LayoutNative : IDisposable
    {
        public const float BucketSize = 64f;

        [ReadOnly] public NativeArray<RiverSegN> Rivers;
        [ReadOnly] public NativeArray<RoadSegN> Roads;
        [ReadOnly] public NativeArray<FlattenRect> Rects;
        [ReadOnly] public NativeArray<LakeN> Lakes;
        [ReadOnly] public NativeArray<float2> LakePoints;
        [ReadOnly] public NativeArray<FieldRect> Fields;
        public SpatialBuckets RiverIdx, RoadIdx, RectIdx, LakeIdx, FieldIdx;
        public float SeaLevel;

        public bool IsCreated => Rivers.IsCreated;

        public static LayoutNative Build(WorldLayout layout, float seaLevel, HydrologySettings hydro, RoadSettings roads, Allocator alloc)
        {
            float half = layout.worldSize * 0.5f;
            float bankFactor = hydro != null ? hydro.bankFactor : 1.6f, minBank = hydro != null ? hydro.minBankWidth : 4f;
            var l = new LayoutNative { SeaLevel = seaLevel };

            // Rivers
            var rivers = new List<RiverSegN>(); var riverBoxes = new List<float4>();
            foreach (var r in layout.rivers)
                for (int i = 0; i < r.points.Count - 1; i++)
                {
                    var s = new RiverSegN
                    {
                        a = r.points[i], b = r.points[i + 1], wa = r.width[i], wb = r.width[i + 1],
                        sa = r.surfaceY[i], sb = r.surfaceY[i + 1], da = r.depth[i], db = r.depth[i + 1],
                        bankFactor = bankFactor, minBank = minBank
                    };
                    float reach = math.max(s.wa, s.wb) * 0.5f * (1f + bankFactor) + minBank + 2f;
                    rivers.Add(s); riverBoxes.Add(Box(s.a, s.b, reach));
                }
            l.Rivers = new NativeArray<RiverSegN>(rivers.ToArray(), alloc);
            l.RiverIdx = SpatialBuckets.Build(riverBoxes, half, BucketSize, alloc);

            // Roads (bridges/tunnels do not grade terrain)
            var roadSegs = new List<RoadSegN>(); var roadBoxes = new List<float4>();
            for (int ri = 0; ri < layout.roads.Count; ri++)
            {
                var r = layout.roads[ri];
                float shoulder = roads != null ? roads.ShoulderFor(r.cls) : RoadSettings.DefaultShoulder(r.cls);
                for (int i = 0; i < r.points.Count - 1; i++)
                {
                    int noGrade = r.cls == RoadClass.Trail ? 1 : 0;
                    if (noGrade == 0)
                    foreach (var c in layout.crossings)
                        if (c.road == ri && (c.kind == CrossingKind.Bridge || c.kind == CrossingKind.Tunnel) && i >= c.startIdx && i < c.endIdx) { noGrade = 1; break; }
                    var s = new RoadSegN { a = r.points[i], b = r.points[i + 1], width = r.width, shoulder = shoulder, cls = (int)r.cls, noGrade = noGrade };
                    roadSegs.Add(s); roadBoxes.Add(Box(s.a.xz, s.b.xz, r.width * 0.5f + shoulder + 2f));
                }
            }
            l.Roads = new NativeArray<RoadSegN>(roadSegs.ToArray(), alloc);
            l.RoadIdx = SpatialBuckets.Build(roadBoxes, half, BucketSize, alloc);

            // Flatten rects
            var rectBoxes = new List<float4>();
            foreach (var f in layout.flattenRects)
            {
                float reach = math.length(f.halfExtents) + f.falloff + 1f;
                rectBoxes.Add(new float4(f.center - reach, f.center + reach));
            }
            l.Rects = new NativeArray<FlattenRect>(layout.flattenRects.ToArray(), alloc);
            l.RectIdx = SpatialBuckets.Build(rectBoxes, half, BucketSize, alloc);

            // Lakes
            var lakes = new List<LakeN>(); var lakePts = new List<float2>(); var lakeBoxes = new List<float4>();
            foreach (var k in layout.lakes)
            {
                float2 mn = new float2(float.MaxValue), mx = new float2(float.MinValue);
                foreach (var p in k.outline) { mn = math.min(mn, p); mx = math.max(mx, p); }
                if (k.outline.Count < 3) { mn = mx = k.center; }
                lakes.Add(new LakeN { min = mn, max = mx, surfaceY = k.surfaceY, start = lakePts.Count, count = k.outline.Count });
                lakePts.AddRange(k.outline);
                lakeBoxes.Add(new float4(mn - 8f, mx + 8f));
            }
            l.Lakes = new NativeArray<LakeN>(lakes.ToArray(), alloc);
            l.LakePoints = new NativeArray<float2>(lakePts.Count > 0 ? lakePts.ToArray() : new float2[1], alloc);
            l.LakeIdx = SpatialBuckets.Build(lakeBoxes, half, BucketSize, alloc);

            // Fields
            var fields = new List<FieldRect>(); var fieldBoxes = new List<float4>();
            foreach (var s in layout.settlements)
                foreach (var f in s.fields)
                {
                    float reach = math.length(f.halfExtents) + 1f;
                    fields.Add(f); fieldBoxes.Add(new float4(f.center - reach, f.center + reach));
                }
            l.Fields = new NativeArray<FieldRect>(fields.ToArray(), alloc);
            l.FieldIdx = SpatialBuckets.Build(fieldBoxes, half, BucketSize, alloc);
            return l;
        }

        private static float4 Box(float2 a, float2 b, float r) => new float4(math.min(a, b) - r, math.max(a, b) + r);

        public void Dispose()
        {
            if (Rivers.IsCreated) Rivers.Dispose();
            if (Roads.IsCreated) Roads.Dispose();
            if (Rects.IsCreated) Rects.Dispose();
            if (Lakes.IsCreated) Lakes.Dispose();
            if (LakePoints.IsCreated) LakePoints.Dispose();
            if (Fields.IsCreated) Fields.Dispose();
            RiverIdx.Dispose(); RoadIdx.Dispose(); RectIdx.Dispose(); LakeIdx.Dispose(); FieldIdx.Dispose();
        }
    }
}
