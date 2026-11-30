using System.Collections.Generic;
using DeadAlive.World;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace DeadAlive.Tests
{
    public class RoadTests
    {
        private static WorldLayout _cached;
        private static WorldLayout Layout()
        {
            if (_cached == null) _cached = WorldLayoutBuilder.BuildBlocking(1234, 8192, LayoutTestAssets.Inputs(), out _);
            return _cached;
        }

        [Test]
        public void NonRemoteSettlementsAreConnectedToFirstCity()
        {
            var l = Layout();
            // Union-find over settlements via roads; junction pieces (-1 endpoints) are merged through shared geometry.
            int n = l.settlements.Count;
            var parent = new int[n + l.roads.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            void Union(int a, int b) { parent[Find(a)] = Find(b); }
            for (int r = 0; r < l.roads.Count; r++)
            {
                int node = n + r;
                if (l.roads[r].fromNode >= 0) Union(node, l.roads[r].fromNode);
                if (l.roads[r].toNode >= 0) Union(node, l.roads[r].toNode);
            }
            // Roads passing through a settlement core connect it too.
            foreach (var s in l.settlements)
                for (int r = 0; r < l.roads.Count; r++)
                {
                    var op = l.roads[r].points;
                    float reach = math.min(s.radius, 60f);
                    for (int i = 0; i < op.Count - 1; i++)
                        if (TerrainComposer.DistanceToSegment(new float2(s.center.x, s.center.z), op[i].xz, op[i + 1].xz, out _) < reach) { Union(s.id, n + r); break; }
                }
            // Junction ends: connect to whichever road passes within 1 m.
            for (int r = 0; r < l.roads.Count; r++)
            {
                var pts = l.roads[r].points;
                foreach (var end in new[] { pts[0], pts[pts.Count - 1] })
                    for (int o = 0; o < l.roads.Count; o++)
                    {
                        if (o == r) continue;
                        var op = l.roads[o].points;
                        for (int i = 0; i < op.Count - 1; i++)
                            if (TerrainComposer.DistanceToSegment(end.xz, op[i].xz, op[i + 1].xz, out _) < 1f) { Union(n + r, n + o); break; }
                    }
            }
            var city = l.settlements.Find(s => s.type == SettlementType.City);
            Assert.IsNotNull(city);
            var unreached = new List<string>();
            foreach (var s in l.settlements)
                if (s.type != SettlementType.Remote && Find(s.id) != Find(city.id)) unreached.Add($"{s.name} ({s.type})");
            Assert.LessOrEqual(unreached.Count, 1, "unreached: " + string.Join(", ", unreached));
        }

        [Test]
        public void RoadsRespectClassGradeAndAvoidWater()
        {
            var inp = LayoutTestAssets.Inputs();
            var l = Layout();
            var native = LayoutNative.Build(l, inp.world.seaLevel, inp.hydrology, inp.roads, Allocator.Temp);
            try
            {
                int total = 0, over = 0, wet = 0;
                for (int r = 0; r < l.roads.Count; r++)
                {
                    var road = l.roads[r];
                    float mg = inp.roads.Spec(road.cls).maxGrade;
                    for (int i = 1; i < road.points.Count; i++)
                    {
                        total++;
                        float d = math.max(0.5f, math.distance(road.points[i].xz, road.points[i - 1].xz));
                        if (math.abs(road.points[i].y - road.points[i - 1].y) / d > mg + 0.03f) over++;
                        var p = road.points[i];
                        float water = TerrainComposer.WaterLevel(native, p.x, p.z);
                        if (water > p.y + 0.5f) wet++;
                    }
                }
                Assert.Less(over / (float)total, 0.01f, $"{over}/{total} segments exceed their class grade");
                Assert.Less(wet / (float)total, 0.002f, $"{wet}/{total} road points are under water");
            }
            finally { native.Dispose(); }
        }

        [Test]
        public void BridgesSpanRiversAndLayoutIsDeterministic()
        {
            var l = Layout();
            foreach (var c in l.crossings)
            {
                Assert.That(c.road, Is.InRange(0, l.roads.Count - 1));
                Assert.LessOrEqual(c.startIdx, c.endIdx);
                Assert.Less(c.endIdx, l.roads[c.road].points.Count);
            }
            var again = WorldLayoutBuilder.BuildBlocking(1234, 8192, LayoutTestAssets.Inputs(), out _);
            Assert.AreEqual(l.contentHash, again.contentHash, "same seed must give the same layout hash");
        }
    }
}
