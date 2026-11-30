using System.Collections.Generic;
using DeadAlive.World;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.Tests
{
    public class ForestTests
    {
        private const int Seed = 1234, Size = 8192, Hr = 129;
        private const float Tile = 512f;
        private static WorldLayout _layout;
        private static LayoutInputs _in;

        private static WorldLayout Layout()
        {
            _in ??= LayoutTestAssets.Inputs();
            return _layout ??= WorldLayoutBuilder.BuildBlocking(Seed, Size, _in, out _);
        }

        /// <summary>Runs the heightmap + tree jobs for the tile containing <paramref name="p"/>.</summary>
        private static List<TreeOut> PlaceTile(float2 p, in WorldGenParams g, in LayoutNative l, in ForestNative f, out float2 origin, uint seed = 99)
        {
            origin = new float2(math.floor((p.x + Size * 0.5f) / Tile) * Tile - Size * 0.5f, math.floor((p.y + Size * 0.5f) / Tile) * Tile - Size * 0.5f);
            var heights = new NativeArray<float>(Hr * Hr, Allocator.TempJob);
            var blocked = new NativeArray<float4>(0, Allocator.TempJob);
            var trees = new NativeList<TreeOut>(4096, Allocator.TempJob);
            try
            {
                new HeightmapJob { Params = g, Layout = l, Origin = origin, Resolution = Hr, TileSize = Tile, Heights = heights }.Schedule(Hr * Hr, 64).Complete();
                new TreePlacementJob
                {
                    Params = g, Layout = l, Forest = f, Heights = heights, Blocked = blocked, HeightRes = Hr, TileSize = Tile,
                    MaxHeight = _in.world.maxHeight, Origin = origin, Seed = seed, MaxTrees = 25000, Output = trees
                }.Schedule().Complete();
                var list = new List<TreeOut>(trees.Length);
                for (int i = 0; i < trees.Length; i++) list.Add(trees[i]);
                return list;
            }
            finally { heights.Dispose(); blocked.Dispose(); trees.Dispose(); }
        }

        private static float SlopeDeg(in WorldGenParams g, in LayoutNative l, float x, float z)
        {
            float d = 4f;
            float dx = (TerrainComposer.Height(g, l, x + d, z) - TerrainComposer.Height(g, l, x - d, z)) / (2f * d);
            float dz = (TerrainComposer.Height(g, l, x, z + d) - TerrainComposer.Height(g, l, x, z - d)) / (2f * d);
            return math.degrees(math.atan(math.sqrt(dx * dx + dz * dz)));
        }

        /// <summary>Flat, unmasked window centres whose biome/density say "forest core" (or "plains").</summary>
        private static List<float2> FindWindows(in WorldGenParams g, in LayoutNative l, in ForestNative f, BiomeType biome, float minDensity, float maxDensity, int want)
        {
            var found = new List<float2>();
            for (int z = -3600; z <= 3600 && found.Count < want; z += 173)
                for (int x = -3600; x <= 3600 && found.Count < want; x += 191)
                {
                    float h = TerrainComposer.Height(g, l, x, z);
                    if (TerrainComposer.Biome(g, l, x, z, h) != biome) continue;
                    float d = TerrainComposer.ForestDensity(g, f, x, z, h, biome);
                    if (d < minDensity || d > maxDensity) continue;
                    bool ok = true;
                    for (int k = 0; k < 9 && ok; k++)
                    {
                        float sx = x - 20 + (k % 3) * 20, sz = z - 20 + (k / 3) * 20;
                        float sh = TerrainComposer.Height(g, l, sx, sz);
                        if (TerrainComposer.Biome(g, l, sx, sz, sh) != biome || TerrainComposer.Surface(l, sx, sz, sh).blockTrees
                            || TerrainComposer.ForestDensity(g, f, sx, sz, sh, biome) < minDensity || SlopeDeg(g, l, sx, sz) > 25f) ok = false;
                    }
                    // Keep windows away from tile borders (spacing is not checked across tiles).
                    float lx = (x + Size * 0.5f) % Tile, lz = (z + Size * 0.5f) % Tile;
                    if (lx < 30f || lz < 30f || lx > Tile - 30f || lz > Tile - 30f) ok = false;
                    if (ok) found.Add(new float2(x, z));
                }
            return found;
        }

        private static float CountPerHa(List<TreeOut> trees, float2 origin, float2 c, float half)
        {
            int n = 0;
            foreach (var t in trees)
            {
                float x = origin.x + t.position.x * Tile, z = origin.y + t.position.z * Tile;
                if (math.abs(x - c.x) < half && math.abs(z - c.y) < half) n++;
            }
            return n / ((half * 2f) * (half * 2f) / 10000f);
        }

        private delegate void NativeBody(in WorldGenParams g, in LayoutNative l, in ForestNative f);

        private static void WithNative(NativeBody body)
        {
            var layout = Layout();
            var g = _in.world.BuildParams(Seed, Size);
            var l = LayoutNative.Build(layout, _in.world.seaLevel, _in.hydrology, _in.roads, Allocator.TempJob);
            var f = _in.world.BuildForest(Seed, Allocator.TempJob);
            try { body(g, l, f); }
            finally { f.Dispose(); l.Dispose(); }
        }

        [Test]
        public void ForestCoresHave250To400TreesPerHectare()
        {
            WithNative((in WorldGenParams g, in LayoutNative l, in ForestNative f) =>
            {
                var windows = FindWindows(g, l, f, BiomeType.Forest, 380f, 1000f, 8);
                Assert.GreaterOrEqual(windows.Count, 3, "not enough flat forest cores found");
                float sum = 0f;
                foreach (var c in windows)
                {
                    var trees = PlaceTile(c, g, l, f, out var o);
                    float perHa = CountPerHa(trees, o, c, 25f);
                    Assert.Greater(perHa, 180f, $"forest core at {c} has only {perHa:F0} trees/ha");
                    sum += perHa;
                }
                float avg = sum / windows.Count;
                Assert.That(avg, Is.InRange(250f, 420f), $"average forest core density {avg:F0}/ha");
            });
        }

        [Test]
        public void PlainsStaySparse()
        {
            WithNative((in WorldGenParams g, in LayoutNative l, in ForestNative f) =>
            {
                var windows = FindWindows(g, l, f, BiomeType.Plains, 0f, 1000f, 6);
                Assert.GreaterOrEqual(windows.Count, 3);
                float sum = 0f;
                foreach (var c in windows) { var trees = PlaceTile(c, g, l, f, out var o); sum += CountPerHa(trees, o, c, 25f); }
                Assert.Less(sum / windows.Count, 40f, "plains average must stay below 40 trees/ha");
            });
        }

        [Test]
        public void NoTreesOnRoadsTrailsLotsOrWater()
        {
            WithNative((in WorldGenParams g, in LayoutNative l, in ForestNative f) =>
            {
                var layout = Layout();
                // Tiles crossed by a trail and by a road near a settlement.
                var probes = new List<float2>();
                var trail = layout.roads.Find(r => r.cls == RoadClass.Trail && r.points.Count > 10);
                Assert.IsNotNull(trail, "layout should contain trails");
                probes.Add(trail.points[trail.points.Count / 2].xz);
                var town = layout.settlements.Find(s => s.type == SettlementType.Town);
                probes.Add(new float2(town.center.x, town.center.z));
                int total = 0, bad = 0;
                foreach (var p in probes)
                {
                    var trees = PlaceTile(p, g, l, f, out var o);
                    foreach (var t in trees)
                    {
                        float x = o.x + t.position.x * Tile, z = o.y + t.position.z * Tile, h = t.position.y * _in.world.maxHeight;
                        total++;
                        var s = TerrainComposer.Surface(l, x, z, h);
                        if (s.blockTrees || s.asphalt > 0.05f || s.trail || h < s.waterY) bad++;
                    }
                }
                Assert.Greater(total, 0);
                Assert.LessOrEqual(bad / (float)total, 0.005f, $"{bad}/{total} trees on masked ground");
            });
        }

        [Test]
        public void VegetationIsDeterministicPerTile()
        {
            WithNative((in WorldGenParams g, in LayoutNative l, in ForestNative f) =>
            {
                var c = new float2(-1200f, 900f);
                var a = PlaceTile(c, g, l, f, out _, 7);
                var b = PlaceTile(c, g, l, f, out _, 7);
                Assert.AreEqual(a.Count, b.Count);
                for (int i = 0; i < a.Count; i++)
                {
                    Assert.AreEqual(a[i].position, b[i].position);
                    Assert.AreEqual(a[i].species, b[i].species);
                }

                var types = new NativeArray<float4>(new[] { new float4(1, 0, 1, 1), new float4(2, 1, 0.5f, 1.5f) }, Allocator.TempJob);
                var blocked = new NativeArray<float4>(0, Allocator.TempJob);
                var u1 = new NativeList<ScatterOut>(Allocator.TempJob); var u2 = new NativeList<ScatterOut>(Allocator.TempJob);
                try
                {
                    var job = new UndergrowthJob { Params = g, Layout = l, Forest = f, Blocked = blocked, Types = types, TileSize = Tile, OpenShare = 0.15f, Origin = new float2(-1536f, 512f), Seed = 5 };
                    job.Output = u1; job.Schedule().Complete();
                    job.Output = u2; job.Schedule().Complete();
                    Assert.Greater(u1.Length, 0);
                    Assert.AreEqual(u1.Length, u2.Length);
                    for (int i = 0; i < u1.Length; i++) Assert.AreEqual(u1[i].position, u2[i].position);
                }
                finally { types.Dispose(); blocked.Dispose(); u1.Dispose(); u2.Dispose(); }
            });
        }

        [Test]
        public void TrailsConnectSettlementsAndAvoidWater()
        {
            WithNative((in WorldGenParams g, in LayoutNative l, in ForestNative f) =>
            {
                var layout = Layout();
                var trails = layout.roads.FindAll(r => r.cls == RoadClass.Trail);
                Assert.GreaterOrEqual(trails.Count, 10, "expected a trail network");
                int pts = 0, wet = 0, anchored = 0;
                foreach (var t in trails)
                {
                    if (t.fromNode >= 0 || t.toNode >= 0) anchored++;
                    foreach (var p in t.points)
                        foreach (var s in layout.settlements)
                            Assert.IsFalse(p.x > s.boundsMin.x && p.z > s.boundsMin.y && p.x < s.boundsMax.x && p.z < s.boundsMax.y,
                                $"trail point inside {s.name}");
                    foreach (var p in t.points)
                    {
                        pts++;
                        float lake = TerrainComposer.WaterLevel(l, p.x, p.z);
                        if (math.max(lake, g.seaLevel) > p.y + 0.5f) wet++;
                    }
                }
                Assert.Less(wet / (float)pts, 0.01f, $"{wet}/{pts} trail points under water");
                Assert.GreaterOrEqual(anchored, trails.Count * 0.8f, "most trail pieces must start or end at a settlement trailhead");
            });
        }

        [Test]
        public void DenseForestBlocksSightButOpenGroundDoesNot()
        {
            WithNative((in WorldGenParams g, in LayoutNative l, in ForestNative f) =>
            {
                var core = FindWindows(g, l, f, BiomeType.Forest, 380f, 1000f, 1);
                var open = FindWindows(g, l, f, BiomeType.Plains, 0f, 0.5f, 1);
                Assert.AreEqual(1, core.Count); Assert.AreEqual(1, open.Count);
                Vector3 V(float2 p, float dx) => new Vector3(p.x + dx, 0f, p.y);
                float forest30 = VegetationQuery.SightVisibility(g, l, f, V(core[0], -15f), V(core[0], 15f));
                float open30 = VegetationQuery.SightVisibility(g, l, f, V(open[0], -15f), V(open[0], 15f));
                Assert.Less(forest30, 0.6f, "30 m through a dense core should hide a player");
                Assert.Greater(open30, 0.95f, "open plains must not occlude");
            });
        }
    }
}
