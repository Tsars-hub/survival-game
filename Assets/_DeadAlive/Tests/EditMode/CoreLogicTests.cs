using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Items;
using DeadAlive.Gameplay.Loot;
using DeadAlive.World;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace DeadAlive.Tests
{
    public class GridContainerTests
    {
        private static GridContainer Make(int w, int h, Dictionary<ushort, Vector2Int> sizes, int maxStack = 1) =>
            new GridContainer(1, w, h, "test", i => sizes.TryGetValue(i.defIndex, out var s) ? s : Vector2Int.one, i => maxStack);

        private static ItemInstance It(uint uid, ushort def, int count = 1) => new ItemInstance { uid = uid, defIndex = def, count = (ushort)count };

        [Test]
        public void PlaceRejectsOverlapAndOutOfBounds()
        {
            var g = Make(4, 3, new Dictionary<ushort, Vector2Int> { { 0, new Vector2Int(2, 2) } });
            Assert.IsTrue(g.TryPlace(It(1, 0), 0, 0, false));
            Assert.IsFalse(g.TryPlace(It(2, 0), 1, 1, false), "overlap");
            Assert.IsFalse(g.TryPlace(It(3, 0), 3, 0, false), "out of bounds");
            Assert.IsTrue(g.TryPlace(It(4, 0), 2, 0, false));
        }

        [Test]
        public void RotationSwapsFootprint()
        {
            var g = Make(3, 1, new Dictionary<ushort, Vector2Int> { { 0, new Vector2Int(1, 3) } });
            Assert.IsFalse(g.TryPlace(It(1, 0), 0, 0, false));
            Assert.IsTrue(g.TryPlace(It(1, 0), 0, 0, true));
        }

        [Test]
        public void AutoPlaceMergesStacksThenPlacesRemainder()
        {
            var g = Make(2, 1, new Dictionary<ushort, Vector2Int>(), maxStack: 10);
            g.TryPlace(It(1, 5, 8), 0, 0, false);
            var incoming = It(2, 5, 6);
            int left = g.TryAutoPlace(ref incoming);
            Assert.AreEqual(0, left);
            Assert.AreEqual(14, g.CountOf(5));
            Assert.AreEqual(2, g.Entries.Count);
        }

        [Test]
        public void AutoPlaceReportsOverflowWhenFull()
        {
            var g = Make(1, 1, new Dictionary<ushort, Vector2Int>());
            g.TryPlace(It(1, 0), 0, 0, false);
            var item = It(2, 1);
            Assert.AreEqual(1, g.TryAutoPlace(ref item));
        }

        [Test]
        public void MoveWithinContainerIgnoresSelf()
        {
            var g = Make(3, 1, new Dictionary<ushort, Vector2Int> { { 0, new Vector2Int(2, 1) } });
            g.TryPlace(It(1, 0), 0, 0, false);
            Assert.IsTrue(g.Move(1, 1, 0, false));
            Assert.IsTrue(g.TryGet(1, out var e));
            Assert.AreEqual(1, e.x);
        }
    }

    public class WorldGenTests
    {
        private static WorldGenSettings LoadSettings() =>
            AssetDatabase.LoadAssetAtPath<WorldGenSettings>("Assets/_DeadAlive/Data/Settings/WorldGenSettings.asset");

        [Test]
        public void SameSeedProducesIdenticalHeights()
        {
            var s = LoadSettings();
            Assert.IsNotNull(s);
            var a = s.BuildParams(1234, 8192);
            var b = s.BuildParams(1234, 8192);
            var zones = new NativeArray<FlattenZone>(0, Allocator.Temp);
            foreach (var p in new[] { new Vector2(-4000, -4000), new Vector2(0, 0), new Vector2(1500, -2200), new Vector2(3900, 3900) })
                Assert.AreEqual(WorldNoise.Height(a, zones, p.x, p.y), WorldNoise.Height(b, zones, p.x, p.y));
            zones.Dispose();
        }

        [Test]
        public void DifferentSeedsDiffer()
        {
            var s = LoadSettings();
            var a = s.BuildParams(1, 8192);
            var b = s.BuildParams(2, 8192);
            var zones = new NativeArray<FlattenZone>(0, Allocator.Temp);
            int diff = 0;
            for (int i = 0; i < 20; i++)
                if (!Mathf.Approximately(WorldNoise.Height(a, zones, i * 300 - 3000, 100), WorldNoise.Height(b, zones, i * 300 - 3000, 100))) diff++;
            zones.Dispose();
            Assert.Greater(diff, 15);
        }

        [Test]
        public void WorldEdgesAreOcean()
        {
            var s = LoadSettings();
            var g = s.BuildParams(777, 8192);
            var zones = new NativeArray<FlattenZone>(0, Allocator.Temp);
            for (int i = 0; i < 16; i++)
            {
                float t = -4000 + i * 500;
                Assert.Less(WorldNoise.Height(g, zones, 4090, t), g.seaLevel, "east edge");
                Assert.Less(WorldNoise.Height(g, zones, t, -4090), g.seaLevel, "south edge");
            }
            zones.Dispose();
        }

        [Test]
        public void FlattenZoneForcesHeight()
        {
            var s = LoadSettings();
            var g = s.BuildParams(5, 8192);
            var zones = new NativeArray<FlattenZone>(1, Allocator.Temp);
            zones[0] = new FlattenZone { center = new Unity.Mathematics.float2(100, 100), radius = 50, falloff = 30, height = 123f };
            Assert.AreEqual(123f, WorldNoise.Height(g, zones, 110, 90), 0.001f);
            zones.Dispose();
        }
    }

    public class LootAndItemTests
    {
        private static ItemDatabase Db() => AssetDatabase.LoadAssetAtPath<ItemDatabase>("Assets/_DeadAlive/Data/Items/ItemDatabase.asset");

        [Test]
        public void ItemDatabaseHasUniqueIdsAndPrefabs()
        {
            var db = Db();
            Assert.IsNotNull(db);
            var ids = new HashSet<string>();
            foreach (var i in db.Items)
            {
                Assert.IsNotNull(i);
                Assert.IsFalse(string.IsNullOrEmpty(i.id));
                Assert.IsTrue(ids.Add(i.id), $"duplicate id {i.id}");
                Assert.IsNotNull(i.worldPrefab, $"{i.id} has no world prefab");
                Assert.Greater(i.weightKg, 0f, $"{i.id} weight");
                Assert.GreaterOrEqual(i.size.x, 1);
                Assert.GreaterOrEqual(i.size.y, 1);
            }
        }

        [Test]
        public void LootRollIsDeterministic()
        {
            var table = AssetDatabase.LoadAssetAtPath<LootTable>("Assets/_DeadAlive/Data/LootTables/Loot_Store_Shelf.asset");
            Assert.IsNotNull(table);
            var r1 = new DeterministicRandom(StableHash.Combine(42u, 99u));
            var r2 = new DeterministicRandom(StableHash.Combine(42u, 99u));
            var a = new List<LootRoll>(); var b = new List<LootRoll>();
            table.Roll(ref r1, 1, 1f, a);
            table.Roll(ref r2, 1, 1f, b);
            Assert.AreEqual(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++) { Assert.AreEqual(a[i].item, b[i].item); Assert.AreEqual(a[i].count, b[i].count); }
        }

        [Test]
        public void LootDistributionMatchesWeights()
        {
            var table = AssetDatabase.LoadAssetAtPath<LootTable>("Assets/_DeadAlive/Data/LootTables/Loot_House_Bathroom.asset");
            var rng = new DeterministicRandom(12345u);
            var counts = new Dictionary<ItemDefinition, int>();
            int total = 0;
            var output = new List<LootRoll>();
            for (int i = 0; i < 10000; i++)
            {
                output.Clear();
                table.Roll(ref rng, 0, 1f, output);
                foreach (var r in output) { counts.TryGetValue(r.item, out int c); counts[r.item] = c + 1; total++; }
            }
            float weightSum = 0f;
            foreach (var e in table.entries) weightSum += LootTable.EffectiveWeight(e, 0);
            foreach (var e in table.entries)
            {
                float expected = LootTable.EffectiveWeight(e, 0) / weightSum;
                float actual = counts.TryGetValue(e.item, out int c) ? c / (float)total : 0f;
                Assert.AreEqual(expected, actual, 0.02f, e.item.id);
            }
        }

        [Test]
        public void NestedContainerSaveRoundTrip()
        {
            var db = Db();
            ContainerService Make()
            {
                var go = new GameObject("cs");
                var cs = go.AddComponent<ContainerService>();
                var so = new SerializedObject(cs);
                so.FindProperty("_database").objectReferenceValue = db;
                so.ApplyModifiedPropertiesWithoutUndo();
                db.MakeActive();
                return cs;
            }
            var a = Make();
            var root = a.CreateContainer(9999, 8, 8, "root");
            var pack = a.CreateItem(db.Get("small_backpack"));
            var inner = a.Get(pack.uid);
            Assert.IsNotNull(inner, "backpack should own a container");
            var beans = a.CreateItem(db.Get("canned_beans"));
            var nails = a.CreateItem(db.Get("nails"), 30);
            Assert.AreEqual(0, inner.TryAutoPlace(ref beans));
            Assert.AreEqual(0, inner.TryAutoPlace(ref nails));
            Assert.AreEqual(0, root.TryAutoPlace(ref pack));
            var data = a.CaptureContainer(root);
            Assert.AreEqual(3, data.items.Count, "flat list should contain backpack + 2 nested items");
            string json = JsonUtility.ToJson(data);

            var b = Make();
            var restoredRoot = b.CreateContainer(9999, 8, 8, "root");
            b.RestoreInto(restoredRoot, JsonUtility.FromJson<ContainerSaveData>(json));
            Assert.AreEqual(1, restoredRoot.Entries.Count);
            var restoredPack = restoredRoot.Entries[0].item;
            var restoredInner = b.Get(restoredPack.uid);
            Assert.IsNotNull(restoredInner);
            Assert.AreEqual(2, restoredInner.Entries.Count);
            Assert.AreEqual(30, restoredInner.CountOf(db.IndexOf("nails")));
            Object.DestroyImmediate(a.gameObject);
            Object.DestroyImmediate(b.gameObject);
        }

        [Test]
        public void StableHashIsStable()
        {
            Assert.AreEqual(StableHash.Fnv1a("dead alive"), StableHash.Fnv1a("dead alive"));
            Assert.AreNotEqual(StableHash.Fnv1a("a"), StableHash.Fnv1a("b"));
        }
    }
}
