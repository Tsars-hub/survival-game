using DeadAlive.World;
using NUnit.Framework;
using UnityEditor;

namespace DeadAlive.Tests
{
    public class HydrologyTests
    {
        private static WorldGenSettings World() => AssetDatabase.LoadAssetAtPath<WorldGenSettings>("Assets/_DeadAlive/Data/Settings/WorldGenSettings.asset");
        private static HydrologySettings Hydro() => AssetDatabase.LoadAssetAtPath<HydrologySettings>("Assets/_DeadAlive/Data/World/HydrologySettings.asset");

        private static (LayoutGrid grid, HydrologyResult result) Solve(int seed)
        {
            var w = World(); var h = Hydro();
            Assert.IsNotNull(w); Assert.IsNotNull(h);
            var grid = LayoutGrid.Build(w.BuildParams(seed, 8192), 8192, h.cellSize);
            return (grid, HydrologySolver.Solve(grid, h));
        }

        [Test]
        public void RiverSurfacesNeverFlowUphill()
        {
            foreach (int seed in new[] { 1234, 777 })
            {
                var (_, r) = Solve(seed);
                Assert.Greater(r.Rivers.Count, 3, $"seed {seed} has too few rivers");
                foreach (var river in r.Rivers)
                    for (int i = 1; i < river.surfaceY.Count; i++)
                        Assert.LessOrEqual(river.surfaceY[i], river.surfaceY[i - 1] + 1e-4f, $"seed {seed}: uphill water");
            }
        }

        [Test]
        public void RiversEndAtValidOutlets()
        {
            var (grid, r) = Solve(1234);
            for (int i = 0; i < r.Rivers.Count; i++)
            {
                var river = r.Rivers[i];
                Assert.AreEqual(river.points.Count, river.width.Count);
                Assert.AreEqual(river.points.Count, river.surfaceY.Count);
                if (river.outlet == RiverOutlet.Lake) Assert.That(river.outletIndex, Is.InRange(0, r.Lakes.Count - 1));
                if (river.outlet == RiverOutlet.River) Assert.That(river.outletIndex, Is.InRange(0, i - 1), "tributaries join earlier (trunk) rivers");
                if (river.outlet == RiverOutlet.Sea) Assert.GreaterOrEqual(river.surfaceY[river.surfaceY.Count - 1], grid.SeaLevel - 1e-3f);
            }
        }

        [Test]
        public void LakesAreDeepAndAboveSea()
        {
            var (grid, r) = Solve(1234);
            Assert.Greater(r.Lakes.Count, 0);
            foreach (var l in r.Lakes)
            {
                Assert.GreaterOrEqual(l.maxDepth, Hydro().lakeMinDepth);
                Assert.Greater(l.surfaceY, grid.SeaLevel);
                Assert.GreaterOrEqual(l.outline.Count, 3);
            }
        }

        [Test]
        public void HydrologyIsDeterministic()
        {
            var (_, a) = Solve(42);
            var (_, b) = Solve(42);
            Assert.AreEqual(a.Rivers.Count, b.Rivers.Count);
            Assert.AreEqual(a.Lakes.Count, b.Lakes.Count);
            for (int i = 0; i < a.Rivers.Count; i++)
            {
                Assert.AreEqual(a.Rivers[i].points.Count, b.Rivers[i].points.Count);
                for (int k = 0; k < a.Rivers[i].points.Count; k++)
                {
                    Assert.AreEqual(a.Rivers[i].points[k].x, b.Rivers[i].points[k].x);
                    Assert.AreEqual(a.Rivers[i].surfaceY[k], b.Rivers[i].surfaceY[k]);
                }
            }
        }
    }
}
