using System.Collections.Generic;
using DeadAlive.Core;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Builds the road hierarchy over the coarse grid:
    /// highways (MST + extra RNG edges over cities/towns) → secondary roads (industrial/hamlets) → dirt tracks (farms/remote).
    /// Paths are A* on a slope/water cost grid; cells already carrying a road are discounted so networks merge,
    /// and stretches that run along existing roads are cut so every junction is a clean T. Pure C#, deterministic.
    /// </summary>
    public sealed class RoadNetworkBuilder
    {
        private static readonly int[] Dx = { 1, 1, 0, -1, -1, -1, 0, 1, 2, 1, -1, -2, -2, -1, 1, 2 };
        private static readonly int[] Dz = { 0, 1, 1, 1, 0, -1, -1, -1, 1, 2, 2, 1, -1, -2, -2, -1 };

        private readonly LayoutGrid _g;
        private readonly HydrologyResult _h;
        private readonly RoadSettings _s;
        private readonly SettlementDensityProfile _profile;
        private readonly WorldLayout _layout;
        private readonly float _seaLevel;

        // Per node: index of a road passing through (-1 none) and whether a settlement core blocks through-traffic.
        private readonly int[] _roadAt;
        private readonly float[] _riverWidth;
        // A* scratch
        private readonly float[] _gCost;
        private readonly int[] _came;
        private readonly int[] _stamp;
        private int _gen;
        private readonly MinHeap _open;

        public readonly List<string> Warnings = new List<string>();

        public RoadNetworkBuilder(LayoutGrid grid, HydrologyResult hydro, RoadSettings settings, SettlementDensityProfile profile, WorldLayout layout)
        {
            _g = grid; _h = hydro; _s = settings; _profile = profile; _layout = layout; _seaLevel = grid.SeaLevel;
            int count = grid.N * grid.N;
            _roadAt = new int[count];
            for (int i = 0; i < count; i++) _roadAt[i] = -1;
            _gCost = new float[count]; _came = new int[count]; _stamp = new int[count];
            _open = new MinHeap(4096);
            _riverWidth = new float[count];
            for (int r = 0; r < layout.rivers.Count; r++)
            {
                var rv = layout.rivers[r];
                for (int i = 0; i < rv.points.Count; i++)
                {
                    int2 n = grid.NodeOf(rv.points[i]);
                    int idx = grid.Index(n.x, n.y);
                    _riverWidth[idx] = math.max(_riverWidth[idx], rv.width[i]);
                }
            }
        }

        public void Build(List<SettlementData> settlements)
        {
            var connected = new List<SettlementData>();

            // 1) Highways between cities and towns.
            var majors = settlements.FindAll(s => LinkOf(s.type) == RoadClass.Highway);
            foreach (var (a, b) in HighwayEdges(majors))
            {
                ConnectPair(a, b, RoadClass.Highway, false);
            }
            connected.AddRange(majors);

            // 2) Secondary roads, then 3) dirt tracks – closest to the existing network first.
            foreach (var cls in new[] { RoadClass.Secondary, RoadClass.Dirt })
            {
                var pending = settlements.FindAll(s => LinkOf(s.type) == cls);
                while (pending.Count > 0)
                {
                    pending.Sort((x, y) =>
                    {
                        float dx = NearestDistance(x, connected), dy = NearestDistance(y, connected);
                        return dx != dy ? dx.CompareTo(dy) : x.id.CompareTo(y.id);
                    });
                    var s = pending[0];
                    pending.RemoveAt(0);
                    var target = Nearest(s, connected);
                    if (target == null) { connected.Add(s); continue; }
                    float dist = math.distance(XZ(s), XZ(target));
                    if (s.type == SettlementType.Remote && dist > 1400f) { connected.Add(s); continue; } // trailhead only
                    ConnectPair(s, target, cls, true);
                    connected.Add(s);
                }
            }

            ComputeEntrances(settlements);
        }

        private RoadClass LinkOf(SettlementType t) => _profile != null && _profile.TryGet(t, out var spec) ? spec.link : RoadClass.Dirt;
        private static float2 XZ(SettlementData s) => new float2(s.center.x, s.center.z);

        private static float NearestDistance(SettlementData s, List<SettlementData> list)
        {
            float best = float.MaxValue;
            foreach (var o in list) best = math.min(best, math.distance(XZ(s), XZ(o)));
            return best;
        }

        private static SettlementData Nearest(SettlementData s, List<SettlementData> list)
        {
            SettlementData best = null; float bd = float.MaxValue;
            foreach (var o in list)
            {
                float d = math.distance(XZ(s), XZ(o));
                if (d < bd || (d == bd && best != null && o.id < best.id)) { bd = d; best = o; }
            }
            return best;
        }

        #region Graph
        private List<(SettlementData, SettlementData)> HighwayEdges(List<SettlementData> nodes)
        {
            var edges = new List<(SettlementData, SettlementData)>();
            int n = nodes.Count;
            if (n < 2) return edges;
            // Prim's MST
            var inTree = new bool[n]; var best = new float[n]; var parent = new int[n];
            for (int i = 0; i < n; i++) { best[i] = float.MaxValue; parent[i] = -1; }
            best[0] = 0f;
            var mst = new HashSet<long>();
            for (int it = 0; it < n; it++)
            {
                int u = -1;
                for (int i = 0; i < n; i++) if (!inTree[i] && (u < 0 || best[i] < best[u])) u = i;
                inTree[u] = true;
                if (parent[u] >= 0) { edges.Add((nodes[parent[u]], nodes[u])); mst.Add(Key(parent[u], u)); }
                for (int v = 0; v < n; v++)
                {
                    if (inTree[v]) continue;
                    float d = math.distance(XZ(nodes[u]), XZ(nodes[v]));
                    if (d < best[v]) { best[v] = d; parent[v] = u; }
                }
            }
            // Extra Relative-Neighbourhood-Graph edges (shortest first) create loops.
            var extra = new List<(float, int, int)>();
            for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n; b++)
                {
                    if (mst.Contains(Key(a, b))) continue;
                    float dab = math.distance(XZ(nodes[a]), XZ(nodes[b]));
                    bool rng = true;
                    for (int c = 0; c < n && rng; c++)
                    {
                        if (c == a || c == b) continue;
                        if (math.max(math.distance(XZ(nodes[a]), XZ(nodes[c])), math.distance(XZ(nodes[b]), XZ(nodes[c]))) < dab) rng = false;
                    }
                    if (rng) extra.Add((dab, a, b));
                }
            extra.Sort((x, y) => x.Item1 != y.Item1 ? x.Item1.CompareTo(y.Item1) : x.Item2 != y.Item2 ? x.Item2.CompareTo(y.Item2) : x.Item3.CompareTo(y.Item3));
            int extraCount = Mathf.RoundToInt(edges.Count * _s.extraHighwayEdges);
            for (int i = 0; i < extra.Count && i < extraCount; i++) edges.Add((nodes[extra[i].Item2], nodes[extra[i].Item3]));
            return edges;
        }

        private static long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        #endregion

        #region Pathfinding
        private void ConnectPair(SettlementData from, SettlementData to, RoadClass cls, bool stopAtRoad)
        {
            int2 a = _g.NodeOf(XZ(from)), b = _g.NodeOf(XZ(to));
            var path = AStar(_g.Index(a.x, a.y), _g.Index(b.x, b.y), cls, stopAtRoad);
            if (path == null) { Warnings.Add($"No {cls} path {from.name} → {to.name}."); return; }
            EmitRoadPieces(path, cls, from, to);
        }

        private List<int> AStar(int start, int goal, RoadClass cls, bool stopAtRoad)
        {
            _gen++;
            _open.Clear();
            int n = _g.N;
            float2 gp = _g.NodePos(goal);
            _gCost[start] = 0f; _came[start] = -1; _stamp[start] = _gen;
            _open.Push(math.distance(_g.NodePos(start), gp), start);
            float maxGrade = _s.Spec(cls).maxGrade;
            int expansions = 0;
            while (_open.Count > 0)
            {
                int c = _open.Pop(out float f);
                float gc = _gCost[c];
                if (f - math.distance(_g.NodePos(c), gp) * 1.15f > gc + 1e-3f) continue; // stale
                if (c == goal || (stopAtRoad && c != start && _roadAt[c] >= 0)) return Reconstruct(c);
                if (++expansions > 120000) break;
                int cx = c % n, cz = c / n;
                float hc = _g.Height[c];
                for (int k = 0; k < 16; k++)
                {
                    int nx = cx + Dx[k], nz = cz + Dz[k];
                    if (!_g.InBounds(nx, nz)) continue;
                    int ni = _g.Index(nx, nz);
                    if (_h.Ocean[ni] || _h.LakeId[ni] >= 0) continue;
                    if (k >= 8)
                    {
                        // Knight move: both intermediate cells must be passable.
                        int ix = cx + (Dx[k] / 2), iz = cz + (Dz[k] / 2);
                        int jx = cx + (Dx[k] - Dx[k] / 2), jz = cz + (Dz[k] - Dz[k] / 2);
                        int ii = _g.Index(ix, iz), ji = _g.Index(jx, jz);
                        if (_h.Ocean[ii] || _h.LakeId[ii] >= 0 || _h.Ocean[ji] || _h.LakeId[ji] >= 0) continue;
                    }
                    float len = _g.Cell * math.sqrt(Dx[k] * Dx[k] + Dz[k] * Dz[k]);
                    float slope = math.abs(_g.Height[ni] - hc) / len;
                    float cost = len * (1f + _s.slopePenalty * slope * slope);
                    if (slope > maxGrade * 2.5f) cost *= 4f;
                    if (slope > _s.maxCellSlope) cost *= 25f;
                    float rw = _riverWidth[ni];
                    if (rw > 0f) cost += rw > _s.fordMaxWidth ? _s.bridgeCostPerMeter * rw : 20f;
                    if (_roadAt[ni] >= 0) cost *= _s.reuseDiscount;
                    float ng = gc + cost;
                    if (_stamp[ni] == _gen && ng >= _gCost[ni]) continue;
                    _stamp[ni] = _gen; _gCost[ni] = ng; _came[ni] = c;
                    _open.Push(ng + math.distance(_g.NodePos(ni), gp) * 1.15f, ni);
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
        #endregion

        #region Polylines
        /// <summary>Cuts the node path into pieces that do not run along existing roads and emits graded RoadPaths.</summary>
        private void EmitRoadPieces(List<int> path, RoadClass cls, SettlementData from, SettlementData to)
        {
            int i = 0, last = path.Count - 1;
            while (i < last)
            {
                // Skip nodes riding on an existing road.
                while (i < last && _roadAt[path[i]] >= 0 && _roadAt[path[i + 1]] >= 0) i++;
                if (i >= last) break;
                int start = i;
                int end = start + 1;
                while (end < last && _roadAt[path[end]] < 0) end++;
                var piece = path.GetRange(start, end - start + 1);
                bool startsAtSettlement = start == 0 && _roadAt[path[0]] < 0;
                bool endsAtSettlement = end == last && _roadAt[path[end]] < 0;
                EmitPiece(piece, cls, startsAtSettlement ? from : null, endsAtSettlement ? to : null);
                i = end;
            }
        }

        private void EmitPiece(List<int> nodes, RoadClass cls, SettlementData startS, SettlementData endS)
        {
            var spec = _s.Spec(cls);
            // Control points; snap junction ends onto the existing road polyline.
            var ctrl = new List<float3>(nodes.Count);
            foreach (int n in nodes) { var p = _g.NodePos(n); ctrl.Add(new float3(p.x, 0f, p.y)); }
            float? pinStart = null, pinEnd = null;
            if (startS != null) { ctrl[0] = new float3(startS.center.x, 0, startS.center.z); pinStart = startS.center.y; }
            else if (_roadAt[nodes[0]] >= 0 && SnapToRoad(_roadAt[nodes[0]], ctrl[0].xz, out var sp)) { ctrl[0] = new float3(sp.x, 0, sp.z); pinStart = sp.y; }
            int last = ctrl.Count - 1;
            if (endS != null) { ctrl[last] = new float3(endS.center.x, 0, endS.center.z); pinEnd = endS.center.y; }
            else if (_roadAt[nodes[last]] >= 0 && SnapToRoad(_roadAt[nodes[last]], ctrl[last].xz, out var ep)) { ctrl[last] = new float3(ep.x, 0, ep.z); pinEnd = ep.y; }

            // Smooth (x,z) then resample.
            var pts2 = new List<float3>(ctrl.Count);
            foreach (var c in ctrl) pts2.Add(new float3(c.x, c.z, 0f));
            for (int it = 0; it < _s.smoothingIterations; it++) pts2 = Chaikin(pts2);
            pts2 = HydrologySolver.Resample(pts2, _s.resampleSpacing);
            if (pts2.Count > 2 && math.distance(pts2[pts2.Count - 1].xy, pts2[pts2.Count - 2].xy) < _s.resampleSpacing * 0.6f)
                pts2.RemoveAt(pts2.Count - 2);
            if (pts2.Count < 2) return;

            var road = new RoadPath { cls = cls, width = spec.width, fromNode = startS != null ? startS.id : -1, toNode = endS != null ? endS.id : -1 };
            var ys = new float[pts2.Count];
            for (int k = 0; k < pts2.Count; k++) ys[k] = math.max(_g.SampleHeight(pts2[k].xy), _seaLevel + 1f);
            Grade(ys, spec.maxGrade, pinStart, pinEnd);
            for (int k = 0; k < pts2.Count; k++) road.points.Add(new float3(pts2[k].x, ys[k], pts2[k].y));

            int roadIndex = _layout.roads.Count;
            _layout.roads.Add(road);
            DetectCrossings(roadIndex);
            MarkRoad(roadIndex);
        }

        private bool SnapToRoad(int roadIndex, float2 p, out float3 snapped)
        {
            snapped = default;
            var r = _layout.roads[roadIndex];
            float best = float.MaxValue;
            for (int i = 0; i < r.points.Count - 1; i++)
            {
                float d = TerrainComposer.DistanceToSegment(p, r.points[i].xz, r.points[i + 1].xz, out float t);
                if (d < best) { best = d; snapped = math.lerp(r.points[i], r.points[i + 1], t); }
            }
            return best < float.MaxValue;
        }

        /// <summary>Moving-average smoothing + max-grade clamping with pinned endpoints.</summary>
        private void Grade(float[] y, float maxGrade, float? pinStart, float? pinEnd)
        {
            int n = y.Length;
            var tmp = new float[n];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < n; i++)
                {
                    float sum = 0f; int c = 0;
                    for (int k = -3; k <= 3; k++) { int j = math.clamp(i + k, 0, n - 1); sum += y[j]; c++; }
                    tmp[i] = sum / c;
                }
                System.Array.Copy(tmp, y, n);
            }
            if (pinStart.HasValue) y[0] = pinStart.Value;
            if (pinEnd.HasValue) y[n - 1] = pinEnd.Value;
            float step = maxGrade * _s.resampleSpacing;
            for (int it = 0; it < 6; it++)
            {
                for (int i = 1; i < n; i++) y[i] = math.clamp(y[i], y[i - 1] - step, y[i - 1] + step);
                if (pinEnd.HasValue) y[n - 1] = pinEnd.Value;
                for (int i = n - 2; i >= 0; i--) y[i] = math.clamp(y[i], y[i + 1] - step, y[i + 1] + step);
                if (pinStart.HasValue) y[0] = pinStart.Value;
            }
        }

        private void MarkRoad(int roadIndex)
        {
            var r = _layout.roads[roadIndex];
            foreach (var p in r.points)
            {
                int2 nd = _g.NodeOf(p.xz);
                int i = _g.Index(nd.x, nd.y);
                if (_roadAt[i] < 0) _roadAt[i] = roadIndex;
            }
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
        #endregion

        #region Crossings
        private void DetectCrossings(int roadIndex)
        {
            var road = _layout.roads[roadIndex];
            var pts = road.points;
            for (int ri = 0; ri < _layout.rivers.Count; ri++)
            {
                var rv = _layout.rivers[ri];
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    float2 a = pts[i].xz, b = pts[i + 1].xz;
                    for (int k = 0; k < rv.points.Count - 1; k++)
                    {
                        float2 c = rv.points[k], d = rv.points[k + 1];
                        if (math.distancesq(a, c) > 400f * 400f) { k += 20; continue; } // coarse skip far segments
                        if (!SegmentsIntersect(a, b, c, d)) continue;
                        float w = rv.width[k], surface = rv.surfaceY[k];
                        if (w <= _s.fordMaxWidth)
                        {
                            _layout.crossings.Add(new RoadCrossing { kind = CrossingKind.Culvert, road = roadIndex, startIdx = i, endIdx = i + 1, deckY = pts[i].y });
                            // Keep the road above the water at the culvert.
                            float minY = surface + 1.2f;
                            for (int j = math.max(0, i - 1); j <= math.min(pts.Count - 1, i + 2); j++)
                                if (pts[j].y < minY) pts[j] = new float3(pts[j].x, minY, pts[j].z);
                        }
                        else AddBridge(roadIndex, i, w, surface);
                        break;
                    }
                }
            }
        }

        private void AddBridge(int roadIndex, int idx, float riverWidth, float surface)
        {
            var pts = _layout.roads[roadIndex].points;
            float halfSpan = riverWidth * 0.5f * (1f + (_s != null ? 0.6f : 0f)) + 8f;
            int steps = Mathf.CeilToInt(halfSpan / _s.resampleSpacing);
            int s = math.max(0, idx - steps), e = math.min(pts.Count - 1, idx + 1 + steps);
            float deck = math.max(surface + 3f, math.max(pts[s].y, pts[e].y));
            for (int j = s; j <= e; j++) pts[j] = new float3(pts[j].x, deck, pts[j].z);
            // Ramp approaches back down to the graded road within the class grade.
            float step = _s.Spec(_layout.roads[roadIndex].cls).maxGrade * _s.resampleSpacing;
            for (int j = s - 1; j >= 0; j--) { float y = math.max(pts[j].y, pts[j + 1].y - step); if (math.abs(y - pts[j].y) < 1e-3f) break; pts[j] = new float3(pts[j].x, y, pts[j].z); }
            for (int j = e + 1; j < pts.Count; j++) { float y = math.max(pts[j].y, pts[j - 1].y - step); if (math.abs(y - pts[j].y) < 1e-3f) break; pts[j] = new float3(pts[j].x, y, pts[j].z); }
            _layout.crossings.Add(new RoadCrossing { kind = CrossingKind.Bridge, road = roadIndex, startIdx = s, endIdx = e, deckY = deck });
        }

        private static bool SegmentsIntersect(float2 p1, float2 p2, float2 p3, float2 p4)
        {
            float2 r = p2 - p1, s = p4 - p3;
            float den = r.x * s.y - r.y * s.x;
            if (math.abs(den) < 1e-6f) return false;
            float2 qp = p3 - p1;
            float t = (qp.x * s.y - qp.y * s.x) / den;
            float u = (qp.x * r.y - qp.y * r.x) / den;
            return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
        }
        #endregion

        #region Entrances
        private void ComputeEntrances(List<SettlementData> settlements)
        {
            foreach (var s in settlements)
            {
                s.entrances.Clear();
                float2 c = XZ(s);
                foreach (var r in _layout.roads)
                {
                    for (int i = 0; i < r.points.Count - 1; i++)
                    {
                        float da = math.distance(r.points[i].xz, c) - s.radius, db = math.distance(r.points[i + 1].xz, c) - s.radius;
                        if (da * db > 0f) continue;
                        float t = da / (da - db + 1e-6f);
                        var p = math.lerp(r.points[i].xz, r.points[i + 1].xz, t);
                        bool dup = false;
                        foreach (var e in s.entrances) if (Vector2.Distance(e, new Vector2(p.x, p.y)) < 25f) { dup = true; break; }
                        if (!dup) s.entrances.Add(new Vector2(p.x, p.y));
                    }
                }
            }
        }
        #endregion
    }
}
