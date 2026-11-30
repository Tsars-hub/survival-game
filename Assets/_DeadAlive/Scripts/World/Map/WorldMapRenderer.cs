using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Renders a top-down map of a <see cref="WorldLayout"/>: hillshaded terrain, water, roads by class, lots,
    /// fields and settlement bounds. Shared by the editor World Preview and the in-game dev map.
    /// </summary>
    public static class WorldMapRenderer
    {
        public struct Options
        {
            public int resolution;
            public bool lots, settlementBounds, roads, water;
            /// <summary>Tint land by canopy density (A12).</summary>
            public bool forest;
            /// <summary>Optional zoom region (world XZ min corner + edge length). regionSize &lt;= 0 renders the whole world.</summary>
            public Vector2 regionMin;
            public float regionSize;
            public static Options Default => new Options { resolution = 1024, lots = true, settlementBounds = true, roads = true, water = true, forest = true };
        }

        public static Color SettlementColor(SettlementType t) => t switch
        {
            SettlementType.City => new Color(0.85f, 0.2f, 0.2f),
            SettlementType.Town => new Color(0.95f, 0.55f, 0.15f),
            SettlementType.Industrial => new Color(0.55f, 0.35f, 0.75f),
            SettlementType.RuralHamlet => new Color(0.95f, 0.85f, 0.2f),
            SettlementType.Farm => new Color(0.6f, 0.45f, 0.25f),
            _ => new Color(0.2f, 0.85f, 0.85f)
        };

        public static Color RoadColor(RoadClass c) => c switch
        {
            RoadClass.Highway => new Color(0.95f, 0.95f, 0.95f),
            RoadClass.Secondary => new Color(0.8f, 0.78f, 0.7f),
            RoadClass.Dirt => new Color(0.55f, 0.42f, 0.28f),
            RoadClass.Trail => new Color(0.78f, 0.62f, 0.38f),
            _ => new Color(0.65f, 0.65f, 0.65f)
        };

        /// <summary>Main thread (uses a Burst job for heights). Caller owns the returned texture.</summary>
        public static Texture2D Render(WorldLayout layout, WorldGenSettings settings, Options o)
        {
            int res = math.max(64, o.resolution);
            bool region = o.regionSize > 0f;
            float size = region ? o.regionSize : layout.worldSize;
            float2 origin = region ? new float2(o.regionMin.x, o.regionMin.y) : new float2(-layout.worldSize * 0.5f);
            float px = size / res;
            var p = settings.BuildParams(layout.seed, layout.worldSize);
            var heights = new float[res * res];
            if (!region)
            {
                var grid = LayoutGrid.Build(p, layout.worldSize, size / (res - 1));
                for (int y = 0; y < res; y++)
                    for (int x = 0; x < res; x++) heights[y * res + x] = grid.Height[grid.Index(math.min(x, grid.N - 1), math.min(y, grid.N - 1))];
            }
            else heights = RegionHeightJob.Sample(p, origin, px, res);
            var cols = new Color32[res * res];
            float sea = settings.seaLevel;
            float[] canopy = o.forest && settings.HasSpecies ? ForestMapJob.Sample(p, settings, layout.seed, heights, origin, px, res) : null;
            var forestCol = new Color(0.12f, 0.26f, 0.12f);
            float slopeScale = 0.08f * (layout.worldSize / res) / px * (region ? 0.25f : 1f);

            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    float h = heights[y * res + x];
                    float hx = heights[y * res + math.min(x + 1, res - 1)] - h;
                    float hz = heights[math.min(y + 1, res - 1) * res + x] - h;
                    float shade = math.saturate(0.75f - (hx + hz) * slopeScale);
                    Color c;
                    if (h < sea) c = Color.Lerp(new Color(0.05f, 0.12f, 0.25f), new Color(0.12f, 0.28f, 0.42f), math.saturate((h - sea + 30f) / 30f));
                    else
                    {
                        float rel = math.saturate((h - sea) / 400f);
                        c = Color.Lerp(new Color(0.36f, 0.48f, 0.26f), new Color(0.55f, 0.52f, 0.45f), rel);
                        if (canopy != null) c = Color.Lerp(c, forestCol, math.saturate(canopy[y * res + x] / 400f) * 0.85f);
                        if (h - sea > 430f) c = Color.Lerp(c, Color.white, math.saturate((h - sea - 430f) / 80f));
                        c *= 0.55f + shade * 0.6f; c.a = 1f;
                    }
                    cols[y * res + x] = c;
                }

            float HeightAtWorld(float2 w)
            {
                int x = math.clamp((int)((w.x - origin.x) / px), 0, res - 1), z = math.clamp((int)((w.y - origin.y) / px), 0, res - 1);
                return heights[z * res + x];
            }
            // Line radius in pixels for a feature of the given world width (at least 0 = 1 px).
            int Rad(float worldWidth, int minimum) => math.max(minimum, (int)math.round(worldWidth * 0.5f / px));
            void Plot(float wx, float wz, Color c, int r = 0)
            {
                int cx = (int)math.floor((wx - origin.x) / px), cz = (int)math.floor((wz - origin.y) / px);
                if (cx < -r - 1 || cz < -r - 1 || cx > res + r || cz > res + r) return;
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        int x = cx + dx, z = cz + dz;
                        if (x < 0 || z < 0 || x >= res || z >= res) continue;
                        cols[z * res + x] = c;
                    }
            }
            void Line(float2 a, float2 b, Color c, int r)
            {
                float m = (r + 1) * px;
                if (math.max(a.x, b.x) < origin.x - m || math.min(a.x, b.x) > origin.x + size + m ||
                    math.max(a.y, b.y) < origin.y - m || math.min(a.y, b.y) > origin.y + size + m) return;
                int steps = math.max(1, (int)(math.distance(a, b) / (px * 0.5f)));
                for (int i = 0; i <= steps; i++) { var q = math.lerp(a, b, i / (float)steps); Plot(q.x, q.y, c, r); }
            }

            if (o.water)
            {
                var lakeCol = new Color(0.16f, 0.36f, 0.55f);
                foreach (var l in layout.lakes)
                {
                    float2 mn = new float2(float.MaxValue), mx = new float2(float.MinValue);
                    foreach (var q in l.outline) { mn = math.min(mn, q); mx = math.max(mx, q); }
                    mn = math.max(mn, origin); mx = math.min(mx, origin + size);
                    for (float z = mn.y; z <= mx.y; z += px)
                        for (float x = mn.x; x <= mx.x; x += px)
                            if (HeightAtWorld(new float2(x, z)) < l.surfaceY && Inside(l.outline, new float2(x, z))) Plot(x, z, lakeCol);
                }
                var riverCol = new Color(0.2f, 0.45f, 0.75f);
                foreach (var r in layout.rivers)
                    for (int i = 0; i < r.points.Count - 1; i++) Line(r.points[i], r.points[i + 1], riverCol, Rad(r.width[i], r.width[i] > 10f && !region ? 1 : 0));
            }
            if (o.lots)
            {
                bool InView(float2 c, float r) => c.x + r >= origin.x && c.y + r >= origin.y && c.x - r <= origin.x + size && c.y - r <= origin.y + size;
                foreach (var s in layout.settlements)
                {
                    if (!InView(new float2((s.boundsMin.x + s.boundsMax.x) * 0.5f, (s.boundsMin.y + s.boundsMax.y) * 0.5f), math.length(s.boundsMax - s.boundsMin))) continue;
                    var fc = new Color(0.62f, 0.55f, 0.3f);
                    foreach (var f in s.fields) if (InView(f.center, math.length(f.halfExtents))) FillRect(f.center, f.halfExtents, f.yaw, fc, px, Plot);
                    foreach (var lot in s.lots)
                    {
                        var c = new float2(lot.position.x, lot.position.z);
                        if (InView(c, lot.size.magnitude)) FillRect(c, new float2(lot.size.x, lot.size.y) * 0.4f, lot.yaw, new Color(0.25f, 0.22f, 0.2f), px, Plot);
                    }
                }
            }
            if (o.roads)
            {
                for (int pass = 0; pass < 5; pass++)
                {
                    var cls = pass == 0 ? RoadClass.Trail : pass == 1 ? RoadClass.Dirt : pass == 2 ? RoadClass.Street : pass == 3 ? RoadClass.Secondary : RoadClass.Highway;
                    foreach (var r in layout.roads)
                    {
                        if (r.cls != cls) continue;
                        int rad = Rad(r.width, cls == RoadClass.Highway && !region ? 1 : 0);
                        bool dashed = cls == RoadClass.Trail;
                        for (int i = 0; i < r.points.Count - 1; i++)
                        {
                            if (dashed && (i & 2) != 0) continue; // dashed footpaths
                            Line(r.points[i].xz, r.points[i + 1].xz, RoadColor(cls), rad);
                        }
                    }
                }
                foreach (var c in layout.crossings)
                {
                    if (c.kind != CrossingKind.Bridge) continue;
                    var r = layout.roads[c.road];
                    for (int i = c.startIdx; i < c.endIdx; i++) Line(r.points[i].xz, r.points[i + 1].xz, Color.black, Rad(r.width + 1f, 1));
                }
            }
            if (o.settlementBounds)
                foreach (var s in layout.settlements)
                {
                    var c = SettlementColor(s.type);
                    Line(s.boundsMin, new float2(s.boundsMax.x, s.boundsMin.y), c, 0);
                    Line(new float2(s.boundsMax.x, s.boundsMin.y), s.boundsMax, c, 0);
                    Line(s.boundsMax, new float2(s.boundsMin.x, s.boundsMax.y), c, 0);
                    Line(new float2(s.boundsMin.x, s.boundsMax.y), s.boundsMin, c, 0);
                    Plot(s.center.x, s.center.z, c, 2);
                }

            var tex = new Texture2D(res, res, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(cols);
            tex.Apply();
            return tex;
        }

        private static void FillRect(float2 c, float2 h, float yaw, Color col, float px, System.Action<float, float, Color, int> plot)
        {
            math.sincos(math.radians(yaw), out float s, out float co);
            for (float z = -h.y; z <= h.y; z += px * 0.7f)
                for (float x = -h.x; x <= h.x; x += px * 0.7f)
                    plot(c.x + x * co + z * s, c.y - x * s + z * co, col, 0);
        }

        private static bool Inside(System.Collections.Generic.List<float2> poly, float2 p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                float2 a = poly[i], b = poly[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y + 1e-9f) + a.x) inside = !inside;
            }
            return inside;
        }
    }
}
