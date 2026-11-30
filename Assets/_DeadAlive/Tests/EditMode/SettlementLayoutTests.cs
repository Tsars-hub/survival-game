using System.Collections.Generic;
using DeadAlive.World;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;

namespace DeadAlive.Tests
{
    public static class LayoutTestAssets
    {
        public static LayoutInputs Inputs() => new LayoutInputs
        {
            world = AssetDatabase.LoadAssetAtPath<WorldGenSettings>("Assets/_DeadAlive/Data/Settings/WorldGenSettings.asset"),
            hydrology = AssetDatabase.LoadAssetAtPath<HydrologySettings>("Assets/_DeadAlive/Data/World/HydrologySettings.asset"),
            roads = AssetDatabase.LoadAssetAtPath<RoadSettings>("Assets/_DeadAlive/Data/World/RoadSettings.asset"),
            density = AssetDatabase.LoadAssetAtPath<SettlementDensityProfile>("Assets/_DeadAlive/Data/World/SettlementDensityProfile.asset"),
            names = AssetDatabase.LoadAssetAtPath<NameParts>("Assets/_DeadAlive/Data/World/NameParts.asset"),
            catalog = AssetDatabase.LoadAssetAtPath<BuildingCatalog>("Assets/_DeadAlive/Data/Buildings/BuildingCatalog.asset"),
        };
    }

    public class LotLayoutTests
    {
        private static WorldLayout _layout;
        private static WorldLayout Layout() => _layout ??= WorldLayoutBuilder.BuildBlocking(1234, 8192, LayoutTestAssets.Inputs(), out _);

        [Test]
        public void EverySettlementWithRoadsHasLots()
        {
            var l = Layout();
            int empty = 0;
            foreach (var s in l.settlements) if (s.lots.Count == 0) empty++;
            Assert.LessOrEqual(empty, l.settlements.Count / 20, $"{empty} settlements without lots");
            foreach (var s in l.settlements)
            {
                if (s.type == SettlementType.City) Assert.GreaterOrEqual(s.lots.Count, 50, s.name);
                Assert.That(s.boundsMax.x, Is.GreaterThan(s.boundsMin.x));
            }
        }

        [Test]
        public void LotsDoNotOverlapRoadsOrWater()
        {
            var inp = LayoutTestAssets.Inputs();
            var l = Layout();
            var native = LayoutNative.Build(l, inp.world.seaLevel, inp.hydrology, inp.roads, Unity.Collections.Allocator.Temp);
            try
            {
                int total = 0, onRoad = 0, wet = 0;
                foreach (var s in l.settlements)
                    foreach (var lot in s.lots)
                    {
                        total++;
                        var surf = TerrainComposer.Surface(native, lot.position.x, lot.position.z, lot.position.y);
                        if (surf.asphalt > 0.5f || surf.dirt > 0.5f) onRoad++;
                        if (TerrainComposer.WaterLevel(native, lot.position.x, lot.position.z) > lot.position.y - 0.5f) wet++;
                    }
                Assert.Greater(total, 500);
                Assert.AreEqual(0, onRoad, "lot centres on roads");
                Assert.AreEqual(0, wet, "lots under water");
            }
            finally { native.Dispose(); }
        }

        [Test]
        public void LotSeedsAreUniqueAndStable()
        {
            var l = Layout();
            var seeds = new HashSet<uint>();
            foreach (var s in l.settlements) foreach (var lot in s.lots) Assert.IsTrue(seeds.Add(lot.seed), "duplicate lot seed");
        }
    }

    public class SiteSelectionTests
    {
        private static (List<SettlementData> sites, HydrologyResult hydro, LayoutGrid grid) Run(int seed)
        {
            var inp = LayoutTestAssets.Inputs();
            Assert.IsTrue(inp.IsValid, "layout inputs missing");
            var p = inp.world.BuildParams(seed, 8192);
            var grid = LayoutGrid.Build(p, 8192, inp.hydrology.cellSize);
            var h = HydrologySolver.Solve(grid, inp.hydrology);
            var sel = new SiteSelector(grid, h, inp.density, p, (uint)seed);
            return (sel.Run(new NameGenerator(inp.names, (uint)seed)), h, grid);
        }

        [Test]
        public void CountsWithinProfileRanges()
        {
            var profile = LayoutTestAssets.Inputs().density;
            foreach (int seed in new[] { 1234, 1, 777, 42, 9001 })
            {
                var (sites, _, _) = Run(seed);
                foreach (var spec in profile.types)
                {
                    int n = sites.FindAll(s => s.type == spec.type).Count;
                    Assert.That(n, Is.InRange(spec.count.x, spec.count.y), $"seed {seed}: {spec.type} count {n}");
                }
            }
        }

        [Test]
        public void SitesAreOnDryLandAndSpaced()
        {
            var (sites, h, grid) = Run(1234);
            var names = new HashSet<string>();
            foreach (var s in sites)
            {
                int2 n = grid.NodeOf(new float2(s.center.x, s.center.z));
                int i = grid.Index(n.x, n.y);
                Assert.IsFalse(h.Ocean[i] || h.LakeId[i] >= 0 || h.RiverId[i] >= 0, $"{s.name} centre is wet");
                Assert.Greater(s.center.y, grid.SeaLevel + 2f);
                Assert.IsTrue(names.Add(s.name), $"duplicate name {s.name}");
                foreach (var o in sites)
                {
                    if (o == s) continue;
                    float d = math.distance(new float2(s.center.x, s.center.z), new float2(o.center.x, o.center.z));
                    Assert.Greater(d, s.radius + o.radius, $"{s.name} overlaps {o.name}");
                }
            }
        }
    }
}
