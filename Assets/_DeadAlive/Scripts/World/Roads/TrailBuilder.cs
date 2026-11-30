using System.Collections.Generic;
using DeadAlive.Core;
using Unity.Mathematics;

namespace DeadAlive.World
{
    /// <summary>
    /// Footpath network (A12): remote sites (cabins, lookouts, camps) are linked to their nearest remote/hamlet
    /// neighbour, and a share of nearby hamlet pairs get a forest trail. Slope-tolerant A* on the layout grid that
    /// avoids lakes, the ocean, wide rivers and settlement interiors. Trails are splat-only and do not grade terrain.
    /// Pure C#, deterministic (runs on the layout worker thread after settlement layout).
    /// </summary>
    public sealed class TrailBuilder
    {
        private readonly LayoutGrid _g;
        private readonly HydrologyResult _h;
        private readonly RoadSettings _s;
        private readonly WorldLayout _layout;
        private readonly float[] _riverWidth, _riverSurface;
        private readonly bool[] _inSettlement;
        private readonly float[] _gCost;
        private readonly int[] _came, _stamp;
        private readonly MinHeap _open = new MinHeap(4096);
        private int _gen;

        public readonly List<string> Warnings = new List<string>();
        public int TrailCount { get; private set; }

        public TrailBuilder(LayoutGrid grid, HydrologyResult hydro, RoadSettings settings, WorldLayout layout)
        {
            _g = grid; _h = hydro; _s = settings; _layout = layout;
            int count = grid.N * grid.N;
            _gCost = new float[count]; _came = new int[count]; _stamp = new int[count];
            _riverWidth = new float[count]; _riverSurface = new float[count];
            foreach (var rv in layout.rivers)
                for (int i = 0; i < rv.points.Count; i++)
                {
                    int2 n = grid.NodeOf(rv.points[i]);
                    int idx = grid.Index(n.x, n.y);
                    if (rv.width[i] > _riverWidth[idx]) { _riverWidth[idx] = rv.width[i]; _riverSurface[idx] = rv.surfaceY[i]; }
                }
            _inSettlement = new bool[count];
            foreach (var s in layout.settlements)
            {
                int2 a = grid.NodeOf(new float2(s.boundsMin.x, s.boundsMin.y)), b = grid.NodeOf(new float2(s.boundsMax.x, s.boundsMax.y));
                for (int z = a.y; z <= b.y; z++) for (int x = a.x; x <= b.x; x++) _inSettlement[grid.Index(x, z)] = true;
            }
        }

        public void Build(uint seed)
        {
            var settlements = _layout.settlements;
            var linked = new HashSet<long>();
            var remotes = settlements.FindAll(s => s.type == SettlementType.Remote);
            var hamlets = settlements.FindAll(s => s.type == SettlementType.RuralHamlet);
            var candidates = new List<SettlementData>(remotes); candidates.AddRange(hamlets);

            // 1) Every remote site → nearest remote/hamlet neighbour.
            foreach (var r in remotes)
            {
                SettlementData best = null; float bd = _s.trailMaxLink;
                foreach (var o in candidates)
                {
                    if (o == r) continue;
                    float d = math.distance(XZ(r), XZ(o));
                    if (d < bd || (d == bd && best != null && o.id < best.id)) { bd = d; best = o; }
                }
                if (best != null && linked.Add(Key(r.id, best.id))) Connect(r, best);
            }

            // 2) A deterministic share of nearby hamlet pairs.
            var rng = new DeterministicRandom(StableHash.Combine(seed, 0x7124u));
            for (int a = 0; a < hamlets.Count; a++)
                for (int b = a + 1; b < hamlets.Count; b++)
                {
                    float d = math.distance(XZ(hamlets[a]), XZ(hamlets[b]));
                    if (d > _s.trailHamletMaxLink || d < 250f) continue;
                    if (!rng.Chance(_s.trailHamletPairShare)) continue;
                    if (linked.Add(Key(hamlets[a].id, hamlets[b].id))) Connect(hamlets[a], hamlets[b]);
                }
        }

        private static float2 XZ(SettlementData s) => new float2(s.center.x, s.center.z);
        private static long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

        private void Connect(SettlementData from, SettlementData to)
        {
            int2 a = _g.NodeOf(XZ(from)), b = _g.NodeOf(XZ(to));
            var path = AStar(_g.Index(a.x, a.y), _g.Index(b.x, b.y));
            if (path == null || path.Count < 2) { Warnings.Add($"No trail {from.name} → {to.name}."); return; }

            var pts = new List<float3>(path.Count);
            foreach (int n in path) { var p = _g.NodePos(n); pts.Add(new float3(p.x, p.y, 0f)); }
            pts[0] = new float3(from.center.x, from.center.z, 0f);
            pts[pts.Count - 1] = new float3(to.center.x, to.center.z, 0f);
            for (int it = 0; it < 2; it++) pts = Chaikin(pts);
            pts = HydrologySolver.Resample(pts, _s.resampleSpacing);
            if (pts.Count < 2) return;

            var trail = new RoadPath { cls = RoadClass.Trail, width = _s.trail.width, fromNode = from.id, toNode = to.id };
            var ys = new float[pts.Count];
            for (int k = 0; k < pts.Count; k++)
            {
                float y = math.max(_g.SampleHeight(pts[k].xy), _g.SeaLevel + 0.5f);
                int2 nd = _g.NodeOf(pts[k].xy);
                int ni = _g.Index(nd.x, nd.y);
                if (_riverWidth[ni] > 0f) y = math.max(y, _riverSurface[ni] + 0.6f); // ford: path stays on the water line
                ys[k] = y;
            }
            ClampGrade(ys, _s.trail.maxGrade * _s.resampleSpacing);

            // Keep only the runs outside settlement bounds: trails begin/end at a trailhead on the settlement edge
            // and never cut through lots or streets.
            var run = new List<float3>();
            bool first = true;
            for (int k = 0; k <= pts.Count; k++)
            {
                bool inside = k == pts.Count || InsideAnySettlement(pts[k].xy, 4f);
                if (!inside) { run.Add(new float3(pts[k].x, ys[k], pts[k].y)); continue; }
                if (run.Count >= 3)
                {
                    bool startsAtFrom = first && math.distance(run[0].xz, XZ(from)) < from.radius + 60f;
                    bool endsAtTo = math.distance(run[run.Count - 1].xz, XZ(to)) < to.radius + 60f;
                    _layout.roads.Add(new RoadPath
                    {
                        cls = RoadClass.Trail, width = trail.width,
                        fromNode = startsAtFrom ? from.id : -1, toNode = endsAtTo ? to.id : -1,
                        points = new List<float3>(run)
                    });
                    TrailCount++;
                    first = false;
                }
                run.Clear();
            }
        }

        private bool InsideAnySettlement(float2 p, float margin)
        {
            foreach (var s in _layout.settlements)
                if (p.x >= s.boundsMin.x - margin && p.y >= s.boundsMin.y - margin && p.x <= s.boundsMax.x + margin && p.y <= s.boundsMax.y + margin) return true;
            return false;
        }

        /// <summary>Only raises points (never digs below the sampled ground) so the polyline respects the class grade.</summary>
        private static void ClampGrade(float[] y, float step)
        {
            int n = y.Length;
            for (int it = 0; it < 4; it++)
            {
                for (int i = 1; i < n; i++) y[i] = math.max(y[i], y[i - 1] - step);
                for (int i = n - 2; i >= 0; i--) y[i] = math.max(y[i], y[i + 1] - step);
            }
        }

        private List<int> AStar(int start, int goal)
        {
            _gen++;
            _open.Clear();
            int n = _g.N;
            float2 gp = _g.NodePos(goal);
            _gCost[start] = 0f; _came[start] = -1; _stamp[start] = _gen;
            _open.Push(math.distance(_g.NodePos(start), gp), start);
            int expansions = 0;
            while (_open.Count > 0)
            {
                int c = _open.Pop(out float f);
                float gc = _gCost[c];
                if (f - math.distance(_g.NodePos(c), gp) > gc + 1e-3f) continue; // stale
                if (c == goal) return Reconstruct(c);
                if (++expansions > 60000) break;
                int cx = c % n, cz = c / n;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = cx + dx, nz = cz + dz;
                        if (!_g.InBounds(nx, nz)) continue;
                        int ni = _g.Index(nx, nz);
                        if (_h.Ocean[ni] || _h.LakeId[ni] >= 0) continue;
                        if (_riverWidth[ni] > _s.fordMaxWidth * 2f) continue; // trails only ford small streams
                        float len = _g.Cell * (dx != 0 && dz != 0 ? 1.41421356f : 1f);
                        float slope = math.abs(_g.Height[ni] - _g.Height[c]) / len;
                        float cost = len * (1f + _s.trailSlopePenalty * slope * slope);
                        if (slope > 0.7f) cost *= 8f;
                        if (_riverWidth[ni] > 0f) cost += 15f;
                        if (_inSettlement[ni] && ni != goal) cost *= 12f;
                        float ng = gc + cost;
                        if (_stamp[ni] == _gen && ng >= _gCost[ni]) continue;
                        _stamp[ni] = _gen; _gCost[ni] = ng; _came[ni] = c;
                        _open.Push(ng + math.distance(_g.NodePos(ni), gp), ni);
                    }
            }
            return null;
        }

        private List<int> Reconstruct(int end)
        {
            var path = new List<int>();
            for (int c = end; c >= 0; c = _came[c]) path.Add(c);
            path.Reverse();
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
    }
}
