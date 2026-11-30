using DeadAlive.World;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.Tests
{
    public class LayoutSerializationTests
    {
        private static WorldLayout Sample()
        {
            var l = new WorldLayout { seed = 1234, worldSize = 8192, settingsHash = 0xABCDEF0123456789UL };
            var r = new RiverPath { outlet = RiverOutlet.Lake, outletIndex = 0 };
            for (int i = 0; i < 5; i++) { r.points.Add(new float2(i * 8, i)); r.width.Add(3 + i); r.surfaceY.Add(60 - i); r.depth.Add(1.5f); }
            l.rivers.Add(r);
            l.lakes.Add(new LakeData { outline = { new float2(0, 0), new float2(10, 0), new float2(10, 10) }, surfaceY = 55, center = new float2(5, 5), maxDepth = 4, areaM2 = 50 });
            var road = new RoadPath { cls = RoadClass.Secondary, width = 7, fromNode = 0, toNode = 1 };
            road.points.Add(new float3(1, 2, 3)); road.points.Add(new float3(4, 5, 6));
            l.roads.Add(road);
            l.crossings.Add(new RoadCrossing { kind = CrossingKind.Bridge, road = 0, startIdx = 0, endIdx = 1, deckY = 61 });
            var s = new SettlementData { id = 3, name = "Testville", type = SettlementType.RuralHamlet, center = new Vector3(1, 2, 3), radius = 80, lootTier = 1, zombieBudget = 12, boundsMin = new Vector2(-10, -20), boundsMax = new Vector2(30, 40), yaw = 15 };
            s.lots.Add(new LotData { buildingId = "Res_SmallHouse", position = new Vector3(4, 5, 6), yaw = 90, size = new Vector2(14, 20), seed = 99, kind = LotKind.Generated });
            s.entrances.Add(new Vector2(7, 8));
            s.fields.Add(new FieldRect { center = new float2(1, 1), halfExtents = new float2(20, 30), yaw = 10 });
            l.settlements.Add(s);
            l.flattenRects.Add(new FlattenRect { center = new float2(4, 6), halfExtents = new float2(7, 10), yaw = 90, height = 52, falloff = 6 });
            l.pois.Add(new PoiPlacement { poiId = "GasStation", position = new float3(9, 9, 9), yaw = 45, settlementId = 3 });
            l.roadside.Add(new RoadsideProp { propId = "Wreck_Sedan", position = new float3(1, 1, 1), yaw = 3, kind = 1 });
            return l;
        }

        [Test]
        public void RoundTripPreservesContent()
        {
            var a = Sample();
            byte[] bytes = LayoutSerializer.Serialize(a);
            var b = LayoutSerializer.Deserialize(bytes);
            Assert.IsNotNull(b);
            Assert.AreEqual(a.contentHash, b.contentHash);
            CollectionAssert.AreEqual(LayoutSerializer.SerializeRaw(a), LayoutSerializer.SerializeRaw(b));
            Assert.AreEqual("Testville", b.settlements[0].name);
            Assert.AreEqual(99u, b.settlements[0].lots[0].seed);
            Assert.AreEqual(RoadClass.Secondary, b.roads[0].cls);
            Assert.AreEqual(CrossingKind.Bridge, b.crossings[0].kind);
        }

        [Test]
        public void HashIsStableAndContentSensitive()
        {
            var a = Sample();
            LayoutSerializer.Serialize(a);
            var b = Sample();
            LayoutSerializer.Serialize(b);
            Assert.AreEqual(a.contentHash, b.contentHash);
            b.settlements[0].lots[0] = new LotData { buildingId = "Res_SmallHouse", position = new Vector3(4, 5, 6.01f), yaw = 90, size = new Vector2(14, 20), seed = 99 };
            LayoutSerializer.Serialize(b);
            Assert.AreNotEqual(a.contentHash, b.contentHash);
        }

        [Test]
        public void CorruptOrForeignDataIsRejected()
        {
            byte[] bytes = LayoutSerializer.Serialize(Sample());
            var wrongVersion = (byte[])bytes.Clone();
            wrongVersion[4] = 0x7F;
            LogAssertIgnore(() => Assert.IsNull(LayoutSerializer.Deserialize(wrongVersion)));
            LogAssertIgnore(() => Assert.IsNull(LayoutSerializer.Deserialize(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 })));
        }

        private static void LogAssertIgnore(System.Action a)
        {
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            try { a(); } finally { UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false; }
        }
    }
}
