using System.Collections.Generic;
using Unity.Mathematics;

namespace DeadAlive.World
{
    /// <summary>Grid-level hydrology output consumed by later layout stages (roads, sites).</summary>
    public sealed class HydrologyResult
    {
        public float[] Filled;     // depression-filled surface
        public int[] FlowTo;       // downstream node index, -1 for sinks (ocean/border)
        public float[] AccumKm2;   // upstream catchment area
        public bool[] Ocean;
        public int[] LakeId;       // -1 = none
        public int[] RiverId;      // -1 = none (coarse cells the river passes through)
        public readonly List<RiverPath> Rivers = new List<RiverPath>();
        public readonly List<LakeData> Lakes = new List<LakeData>();
    }

    /// <summary>
    /// Deterministic drainage simulation on the coarse <see cref="LayoutGrid"/>:
    /// priority-flood (Barnes 2014, epsilon variant) → D8 flow → accumulation → lakes + river polylines.
    /// Pure C#, safe for worker threads.
    /// </summary>
    public static class HydrologySolver
    {
        private static readonly int[] Dx = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] Dz = { 0, 1, 1, 1, 0, -1, -1, -1 };

        public static HydrologyResult Solve(LayoutGrid g, HydrologySettings s)
        {
            int n = g.N, count = n * n;
            var r = new HydrologyResult
            {
                Filled = new float[count], FlowTo = new int[count], AccumKm2 = new float[count],
                Ocean = new bool[count], LakeId = new int[count], RiverId = new int[count]
            };
            for (int i = 0; i < count; i++) { r.LakeId[i] = -1; r.RiverId[i] = -1; r.FlowTo[i] = -1; }

            var order = PriorityFlood(g, s.floodEpsilon, r.Filled);
            for (int i = 0; i < count; i++) r.Ocean[i] = r.Filled[i] < g.SeaLevel + 0.25f;

            ComputeFlow(g, r);
            Accumulate(g, r, order);
            ExtractLakes(g, s, r);
            ExtractRivers(g, s, r);
            return r;
        }

        #region Flood + flow
        /// <summary>Fills depressions; returns node indices in processing (ascending filled-height) order.</summary>
        private static int[] PriorityFlood(LayoutGrid g, float eps, float[] filled)
        {
            int n = g.N, count = n * n;
            var closed = new bool[count];
            var heap = new MinHeap(n * 8);
            var order = new int[count];
            int oc = 0;
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                    if (g.IsBorder(x, z))
                    {
                        int i = g.Index(x, z);
                        filled[i] = g.Height[i];
                        closed[i] = true;
                        heap.Push(filled[i], i);
                    }
            while (heap.Count > 0)
            {
                int c = heap.Pop(out float ch);
                order[oc++] = c;
                int cx = c % n, cz = c / n;
                for (int k = 0; k < 8; k++)
                {
                    int nx = cx + Dx[k], nz = cz + Dz[k];
                    if (!g.InBounds(nx, nz)) continue;
                    int ni = g.Index(nx, nz);
                    if (closed[ni]) continue;
                    closed[ni] = true;
                    filled[ni] = math.max(g.Height[ni], ch + eps);
                    heap.Push(filled[ni], ni);
                }
            }
            return order;
        }

        private static void ComputeFlow(LayoutGrid g, HydrologyResult r)
        {
            int n = g.N;
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    int i = g.Index(x, z);
                    if (g.IsBorder(x, z)) continue;
                    float best = 0f; int bi = -1;
                    for (int k = 0; k < 8; k++)
                    {
                        int ni = g.Index(x + Dx[k], z + Dz[k]);
                        float drop = (r.Filled[i] - r.Filled[ni]) / ((k & 1) == 1 ? 1.41421356f : 1f);
                        if (drop > best) { best = drop; bi = ni; }
                    }
                    r.FlowTo[i] = bi;
                }
        }

        private static void Accumulate(LayoutGrid g, HydrologyResult r, int[] ascendingOrder)
        {
            float cellKm2 = g.Cell * g.Cell / 1e6f;
            for (int i = 0; i < r.AccumKm2.Length; i++) r.AccumKm2[i] = cellKm2;
            for (int k = ascendingOrder.Length - 1; k >= 0; k--)
            {
                int i = ascendingOrder[k];
                int d = r.FlowTo[i];
                if (d >= 0) r.AccumKm2[d] += r.AccumKm2[i];
            }
        }
        #endregion

        #region Lakes
        private static void ExtractLakes(LayoutGrid g, HydrologySettings s, HydrologyResult r)
        {
            int n = g.N, count = n * n;
            float cellKm2 = g.Cell * g.Cell / 1e6f;
            var visited = new bool[count];
            var stack = new Stack<int>();
            var candidates = new List<(List<int> cells, float level, float depth, float area, float2 center)>();
            for (int start = 0; start < count; start++)
            {
                if (visited[start] || r.Ocean[start] || r.Filled[start] - g.Height[start] < 0.5f) continue;
                var comp = new List<int>();
                stack.Push(start); visited[start] = true;
                float level = float.MaxValue;
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    comp.Add(c);
                    level = math.min(level, r.Filled[c]);
                    int cx = c % n, cz = c / n;
                    for (int k = 0; k < 8; k += 2)
                    {
                        int nx = cx + Dx[k], nz = cz + Dz[k];
                        if (!g.InBounds(nx, nz)) continue;
                        int ni = g.Index(nx, nz);
                        if (visited[ni] || r.Ocean[ni] || r.Filled[ni] - g.Height[ni] < 0.5f) continue;
                        visited[ni] = true;
                        stack.Push(ni);
                    }
                }
                float maxDepth = 0f; int wet = 0; float2 sum = 0;
                foreach (int c in comp)
                {
                    float d = level - g.Height[c];
                    if (d <= 0f) continue;
                    wet++; maxDepth = math.max(maxDepth, d); sum += g.NodePos(c);
                }
                float area = wet * cellKm2;
                if (maxDepth < s.lakeMinDepth || area < s.lakeMinAreaKm2 || area > s.lakeMaxAreaKm2) continue;
                candidates.Add((comp, level, maxDepth, area, sum / math.max(1, wet)));
            }

            // Largest * deepest first; ties by first cell index for determinism.
            candidates.Sort((a, b) =>
            {
                float sa = a.area * math.sqrt(a.depth), sb = b.area * math.sqrt(b.depth);
                return sa != sb ? sb.CompareTo(sa) : a.cells[0].CompareTo(b.cells[0]);
            });
            for (int k = 0; k < candidates.Count && r.Lakes.Count < s.maxLakes; k++)
            {
                var c = candidates[k];
                int id = r.Lakes.Count;
                foreach (int cell in c.cells) if (c.level - g.Height[cell] > 0f) r.LakeId[cell] = id;
                r.Lakes.Add(new LakeData
                {
                    surfaceY = c.level, center = c.center, maxDepth = c.depth, areaM2 = c.area * 1e6f,
                    outline = TraceOutline(g, r.LakeId, id)
                });
            }
        }

        /// <summary>Outer boundary of the lake's cells (dilated by half a cell) as a CCW polygon.</summary>
        private static List<float2> TraceOutline(LayoutGrid g, int[] lakeId, int id)
        {
            int n = g.N;
            bool In(int x, int z) => g.InBounds(x, z) && lakeId[g.Index(x, z)] == id;
            // Directed boundary edges between cell corners; corner (x,z) = node (x,z) shifted by -half cell.
            var next = new Dictionary<long, List<long>>();
            long Key(int x, int z) => ((long)x << 32) | (uint)z;
            void Edge(int ax, int az, int bx, int bz)
            {
                long a = Key(ax, az);
                if (!next.TryGetValue(a, out var l)) next[a] = l = new List<long>(2);
                l.Add(Key(bx, bz));
            }
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    if (!In(x, z)) continue;
                    if (!In(x, z - 1)) Edge(x, z, x + 1, z);
                    if (!In(x + 1, z)) Edge(x + 1, z, x + 1, z + 1);
                    if (!In(x, z + 1)) Edge(x + 1, z + 1, x, z + 1);
                    if (!In(x - 1, z)) Edge(x, z + 1, x, z);
                }
            List<float2> best = null; float bestArea = 0f;
            var keys = new List<long>(next.Keys);
            keys.Sort();
            foreach (long startKey in keys)
            {
                if (!next.TryGetValue(startKey, out var outs) || outs.Count == 0) continue;
                var loop = new List<float2>();
                long cur = startKey;
                for (int guard = 0; guard < 100000; guard++)
                {
                    if (!next.TryGetValue(cur, out var o) || o.Count == 0) break;
                    long nxt = o[o.Count - 1];
                    o.RemoveAt(o.Count - 1);
                    int cx = (int)(cur >> 32), cz = (int)(cur & 0xffffffff);
                    loop.Add(new float2(-g.Half + (cx - 0.5f) * g.Cell, -g.Half + (cz - 0.5f) * g.Cell));
                    cur = nxt;
                    if (cur == startKey) break;
                }
                float area = math.abs(PolygonArea(loop));
                if (loop.Count >= 3 && area > bestArea) { bestArea = area; best = loop; }
            }
            return Simplify(best ?? new List<float2>());
        }

        public static float PolygonArea(List<float2> p)
        {
            float a = 0f;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) a += (p[j].x * p[i].y) - (p[i].x * p[j].y);
            return a * 0.5f;
        }

        private static List<float2> Simplify(List<float2> p)
        {
            if (p.Count < 4) return p;
            var o = new List<float2>(p.Count);
            for (int i = 0; i < p.Count; i++)
            {
                float2 a = p[(i - 1 + p.Count) % p.Count], b = p[i], c = p[(i + 1) % p.Count];
                float2 ab = b - a, bc = c - b;
                if (math.abs(ab.x * bc.y - ab.y * bc.x) > 1e-3f) o.Add(b);
            }
            return o;
        }
        #endregion

        #region Rivers
        private static void ExtractRivers(LayoutGrid g, HydrologySettings s, HydrologyResult r)
        {
            int n = g.N, count = n * n;
            bool IsRiver(int i) => i >= 0 && !r.Ocean[i] && r.LakeId[i] < 0 && r.AccumKm2[i] >= s.streamThresholdKm2;

            // Upstream river neighbours of each river cell.
            var upstream = new List<int>[count];
            for (int i = 0; i < count; i++)
            {
                if (!IsRiver(i)) continue;
                int d = r.FlowTo[i];
                if (d >= 0 && IsRiver(d)) (upstream[d] ??= new List<int>(2)).Add(i);
            }

            // Mouths: river cells whose downstream is not a river cell (ocean, lake, border). Biggest first.
            var mouths = new List<int>();
            for (int i = 0; i < count; i++)
                if (IsRiver(i) && !IsRiver(r.FlowTo[i])) mouths.Add(i);
            mouths.Sort((a, b) => r.AccumKm2[b] != r.AccumKm2[a] ? r.AccumKm2[b].CompareTo(r.AccumKm2[a]) : a.CompareTo(b));

            // Each queued item: (mouth cell, river it joins (-1 if none), index in that river's cell chain).
            var queue = new Queue<(int cell, int joinRiver)>();
            foreach (int m in mouths) queue.Enqueue((m, -1));
            var chains = new List<List<int>>();
            var joins = new List<int>();

            while (queue.Count > 0)
            {
                var (mouth, joinRiver) = queue.Dequeue();
                if (r.RiverId[mouth] >= 0) continue;
                int id = chains.Count;
                var chain = new List<int>();
                int cur = mouth;
                while (cur >= 0 && r.RiverId[cur] < 0)
                {
                    r.RiverId[cur] = id;
                    chain.Add(cur);
                    var ups = upstream[cur];
                    int main = -1;
                    if (ups != null)
                    {
                        foreach (int u in ups)
                            if (r.RiverId[u] < 0 && (main < 0 || r.AccumKm2[u] > r.AccumKm2[main] || (r.AccumKm2[u] == r.AccumKm2[main] && u < main))) main = u;
                        foreach (int u in ups)
                            if (u != main && r.RiverId[u] < 0) queue.Enqueue((u, id));
                    }
                    cur = main;
                }
                chain.Reverse(); // source → mouth
                chains.Add(chain);
                joins.Add(joinRiver);
            }

            // Convert chains to smoothed, resampled RiverPaths. Trunks were created before their tributaries.
            var chainToRiver = new int[chains.Count];
            for (int c = 0; c < chains.Count; c++)
            {
                chainToRiver[c] = -1;
                var chain = chains[c];
                int mouth = chain[chain.Count - 1];
                int down = r.FlowTo[mouth];
                bool fromLake = chain.Count > 0 && IsLakeOutflow(g, r, chain[0]);
                float length = (chain.Count - 1) * g.Cell;
                if (length < s.minRiverLength && !fromLake) { foreach (int i in chain) r.RiverId[i] = -1; continue; }

                var path = BuildPath(g, s, r, chain);
                if (path.points.Count < 2) { foreach (int i in chain) r.RiverId[i] = -1; continue; }

                if (joins[c] >= 0 && chainToRiver[joins[c]] >= 0)
                {
                    path.outlet = RiverOutlet.River;
                    path.outletIndex = chainToRiver[joins[c]];
                    // Tributary surface must end at (or above) the trunk surface at the confluence.
                    var trunk = r.Rivers[path.outletIndex];
                    float target = NearestSurface(trunk, path.points[path.points.Count - 1]);
                    for (int i = 0; i < path.surfaceY.Count; i++) path.surfaceY[i] = math.max(path.surfaceY[i], target);
                }
                else if (down >= 0 && r.LakeId[down] >= 0)
                {
                    path.outlet = RiverOutlet.Lake;
                    path.outletIndex = r.LakeId[down];
                    float target = r.Lakes[path.outletIndex].surfaceY;
                    for (int i = 0; i < path.surfaceY.Count; i++) path.surfaceY[i] = math.max(path.surfaceY[i], target);
                }
                else if (down >= 0 && r.Ocean[down] || down < 0)
                {
                    path.outlet = RiverOutlet.Sea;
                    for (int i = 0; i < path.surfaceY.Count; i++) path.surfaceY[i] = math.max(path.surfaceY[i], g.SeaLevel);
                }
                else path.outlet = RiverOutlet.Sink;

                // Lake outflows start at the lake surface.
                if (fromLake)
                {
                    int lake = UpstreamLake(g, r, chain[0]);
                    if (lake >= 0) path.surfaceY[0] = math.min(path.surfaceY[0], r.Lakes[lake].surfaceY);
                    for (int i = 1; i < path.surfaceY.Count; i++) path.surfaceY[i] = math.min(path.surfaceY[i], path.surfaceY[i - 1]);
                }

                chainToRiver[c] = r.Rivers.Count;
                r.Rivers.Add(path);
            }

            // Re-map RiverId from chain ids to final river indices.
            for (int i = 0; i < count; i++)
                if (r.RiverId[i] >= 0) r.RiverId[i] = chainToRiver[r.RiverId[i]];
        }

        private static bool IsLakeOutflow(LayoutGrid g, HydrologyResult r, int cell) => UpstreamLake(g, r, cell) >= 0;

        private static int UpstreamLake(LayoutGrid g, HydrologyResult r, int cell)
        {
            int n = g.N, cx = cell % n, cz = cell / n;
            for (int k = 0; k < 8; k++)
            {
                int nx = cx + Dx[k], nz = cz + Dz[k];
                if (!g.InBounds(nx, nz)) continue;
                int ni = g.Index(nx, nz);
                if (r.LakeId[ni] >= 0 && r.FlowTo[ni] == cell) return r.LakeId[ni];
            }
            return -1;
        }

        private static float NearestSurface(RiverPath river, float2 p)
        {
            float best = float.MaxValue, y = river.surfaceY[river.surfaceY.Count - 1];
            for (int i = 0; i < river.points.Count; i++)
            {
                float d = math.distancesq(river.points[i], p);
                if (d < best) { best = d; y = river.surfaceY[i]; }
            }
            return y;
        }

        private static RiverPath BuildPath(LayoutGrid g, HydrologySettings s, HydrologyResult r, List<int> chain)
        {
            // Control points: (x, z, catchment). Extend the mouth one cell downstream so the river reaches the outlet.
            var pts = new List<float3>(chain.Count + 1);
            foreach (int c in chain) { var p = g.NodePos(c); pts.Add(new float3(p.x, p.y, r.AccumKm2[c])); }
            int down = r.FlowTo[chain[chain.Count - 1]];
            if (down >= 0) { var p = g.NodePos(down); pts.Add(new float3(p.x, p.y, r.AccumKm2[chain[chain.Count - 1]])); }

            for (int it = 0; it < s.smoothingIterations; it++) pts = Chaikin(pts);
            pts = Resample(pts, s.resampleSpacing);

            var path = new RiverPath();
            float prevSurface = float.MaxValue;
            for (int i = 0; i < pts.Count; i++)
            {
                float2 p = pts[i].xy;
                float area = pts[i].z;
                float width = math.clamp(s.widthPerSqrtKm2 * math.sqrt(area), s.minWidth, s.maxWidth);
                float depth = math.clamp(width * s.depthPerWidth, s.minDepth, s.maxDepth);
                // Lowest natural terrain across the channel keeps banks above water.
                float h = math.min(g.SampleHeight(p), math.min(g.SampleHeight(p + new float2(width, 0)), g.SampleHeight(p - new float2(width, 0))));
                h = math.min(h, math.min(g.SampleHeight(p + new float2(0, width)), g.SampleHeight(p - new float2(0, width))));
                float surface = h - s.surfaceBelowTerrain;
                if (i > 0) surface = math.min(surface, prevSurface - s.minSurfaceSlope * s.resampleSpacing);
                prevSurface = surface;
                path.points.Add(p); path.width.Add(width); path.depth.Add(depth); path.surfaceY.Add(surface);
            }
            return path;
        }

        private static List<float3> Chaikin(List<float3> p)
        {
            if (p.Count < 3) return p;
            var o = new List<float3>(p.Count * 2) { p[0] };
            for (int i = 0; i < p.Count - 1; i++)
            {
                o.Add(math.lerp(p[i], p[i + 1], 0.25f));
                o.Add(math.lerp(p[i], p[i + 1], 0.75f));
            }
            o.Add(p[p.Count - 1]);
            return o;
        }

        public static List<float3> Resample(List<float3> p, float spacing)
        {
            var o = new List<float3>();
            if (p.Count == 0) return o;
            o.Add(p[0]);
            float carry = 0f;
            for (int i = 0; i < p.Count - 1; i++)
            {
                float2 a = p[i].xy, b = p[i + 1].xy;
                float seg = math.distance(a, b);
                if (seg < 1e-4f) continue;
                float t = spacing - carry;
                while (t <= seg)
                {
                    o.Add(math.lerp(p[i], p[i + 1], t / seg));
                    t += spacing;
                }
                carry = seg - (t - spacing);
            }
            // Always end exactly on the final control point (junction snapping depends on it).
            if (math.distance(o[o.Count - 1].xy, p[p.Count - 1].xy) > spacing * 0.3f || o.Count == 1) o.Add(p[p.Count - 1]);
            else o[o.Count - 1] = p[p.Count - 1];
            return o;
        }
        #endregion
    }
}
