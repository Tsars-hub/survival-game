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
            public static Options Default => new Options { resolution = 1024, lots = true, settlementBounds = true, roads = true, water = true };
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
            _ => new Color(0.65f, 0.65f, 0.65f)
        };

        /// <summary>Main thread (uses a Burst job for heights). Caller owns the returned texture.</summary>
        public static Texture2D Render(WorldLayout layout, WorldGenSettings settings, Options o)
        {
            int res = math.max(64, o.resolution);
            float size = layout.worldSize, half = size * 0.5f, px = size / res;
            var p = settings.BuildParams(layout.seed, layout.worldSize);
            var grid = LayoutGrid.Build(p, layout.worldSize, size / (res - 1));
            var cols = new Color32[res * res];
            float sea = settings.seaLevel;

            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    int gi = grid.Index(math.min(x, grid.N - 1), math.min(y, grid.N - 1));
                    float h = grid.Height[gi];
                    float hx = grid.Height[grid.Index(math.min(x + 1, grid.N - 1), math.min(y, grid.N - 1))] - h;
                    float hz = grid.Height[grid.Index(math.min(x, grid.N - 1), math.min(y + 1, grid.N - 1))] - h;
                    float shade = math.saturate(0.75f - (hx + hz) * 0.08f);
                    Color c;
                    if (h < sea) c = Color.Lerp(new Color(0.05f, 0.12f, 0.25f), new Color(0.12f, 0.28f, 0.42f), math.saturate((h - sea + 30f) / 30f));
                    else
                    {
                        float rel = math.saturate((h - sea) / 400f);
                        c = Color.Lerp(new Color(0.36f, 0.48f, 0.26f), new Color(0.55f, 0.52f, 0.45f), rel);
                        if (h - sea > 430f) c = Color.Lerp(c, Color.white, math.saturate((h - sea - 430f) / 80f));
                        c *= 0.55f + shade * 0.6f; c.a = 1f;
                    }
                    cols[y * res + x] = c;
                }

            int ToPx(float w) => (int)math.floor((w + half) / px);
            void Plot(float wx, float wz, Color c, int r = 0)
            {
                int cx = ToPx(wx), cz = ToPx(wz);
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
                    for (float z = mn.y; z <= mx.y; z += px)
                        for (float x = mn.x; x <= mx.x; x += px)
                            if (Inside(l.outline, new float2(x, z)) && grid.SampleHeight(new float2(x, z)) < l.surfaceY) Plot(x, z, lakeCol);
                }
                var riverCol = new Color(0.2f, 0.45f, 0.75f);
                foreach (var r in layout.rivers)
                    for (int i = 0; i < r.points.Count - 1; i++) Line(r.points[i], r.points[i + 1], riverCol, r.width[i] > 10f ? 1 : 0);
            }
            if (o.lots)
            {
                foreach (var s in layout.settlements)
                {
                    var fc = new Color(0.62f, 0.55f, 0.3f);
                    foreach (var f in s.fields) FillRect(f.center, f.halfExtents, f.yaw, fc, px, Plot);
                    foreach (var lot in s.lots) FillRect(new float2(lot.position.x, lot.position.z), new float2(lot.size.x, lot.size.y) * 0.4f, lot.yaw, new Color(0.25f, 0.22f, 0.2f), px, Plot);
                }
            }
            if (o.roads)
            {
                for (int pass = 0; pass < 4; pass++)
                {
                    var cls = pass == 0 ? RoadClass.Dirt : pass == 1 ? RoadClass.Street : pass == 2 ? RoadClass.Secondary : RoadClass.Highway;
                    foreach (var r in layout.roads)
                    {
                        if (r.cls != cls) continue;
                        int rad = cls == RoadClass.Highway ? 1 : 0;
                        for (int i = 0; i < r.points.Count - 1; i++) Line(r.points[i].xz, r.points[i + 1].xz, RoadColor(cls), rad);
                    }
                }
                foreach (var c in layout.crossings)
                {
                    if (c.kind != CrossingKind.Bridge) continue;
                    var r = layout.roads[c.road];
                    for (int i = c.startIdx; i < c.endIdx; i++) Line(r.points[i].xz, r.points[i + 1].xz, Color.black, 1);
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
