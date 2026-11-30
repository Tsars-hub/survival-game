using System.Collections.Generic;
using DeadAlive.World;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeadAlive.Tests
{
    public class BuildingGeneratorTests
    {
        private static BuildingLibrary Lib()
        {
            var lib = AssetDatabase.LoadAssetAtPath<BuildingLibrary>("Assets/_DeadAlive/Data/World/Buildings/BuildingLibrary.asset");
            Assert.IsNotNull(lib, "BuildingLibrary missing – run Dead Alive/Setup/Generate Building Assets");
            Assert.IsNotNull(lib.kit);
            Assert.Greater(lib.archetypes.Length, 15);
            return lib;
        }

        private static IEnumerable<(BuildingArchetype a, uint seed)> Cases(BuildingLibrary lib, int seeds)
        {
            foreach (var a in lib.archetypes)
                for (int s = 0; s < seeds; s++) yield return (a, (uint)(s * 2654435761u + 17u));
        }

        [Test]
        public void PlansAreDeterministic()
        {
            var lib = Lib();
            foreach (var (a, seed) in Cases(lib, 3))
            {
                var p1 = FloorPlanner.Plan(a, seed, lib.kit);
                var p2 = FloorPlanner.Plan(a, seed, lib.kit);
                Assert.AreEqual(p1.rooms.Count, p2.rooms.Count, a.id);
                Assert.AreEqual(p1.walls.Count, p2.walls.Count, a.id);
                Assert.AreEqual(p1.furniture.Count, p2.furniture.Count, a.id);
                for (int i = 0; i < p1.walls.Count; i++) Assert.AreEqual(p1.walls[i].openings.Count, p2.walls[i].openings.Count, a.id);
                for (int i = 0; i < p1.furniture.Count; i++) Assert.AreEqual(p1.furniture[i].position, p2.furniture[i].position, a.id);
            }
        }

        [Test]
        public void AssembledBuildingsAreDeterministic()
        {
            var lib = Lib();
            var root = new GameObject("__TestRoot");
            try
            {
                foreach (var a in lib.archetypes)
                {
                    var lot = new LotData { buildingId = a.id, seed = 12345u, kind = LotKind.Generated };
                    var g1 = BuildingGenerator.Build(a, lot, lib.kit, root.transform, out _);
                    var g2 = BuildingGenerator.Build(a, lot, lib.kit, root.transform, out _);
                    var b1 = g1.GetComponent<GeneratedBuilding>(); var b2 = g2.GetComponent<GeneratedBuilding>();
                    Assert.AreEqual(b1.SocketCount, b2.SocketCount, a.id);
                    Assert.AreEqual(Verts(b1), Verts(b2), a.id);
                    var ids1 = g1.GetComponentsInChildren<DeadAlive.Core.IStableIdentity>(true);
                    var ids2 = g2.GetComponentsInChildren<DeadAlive.Core.IStableIdentity>(true);
                    Assert.AreEqual(ids1.Length, ids2.Length, a.id);
                    for (int i = 0; i < ids1.Length; i++)
                        Assert.AreEqual(((Component)ids1[i]).gameObject.name, ((Component)ids2[i]).gameObject.name, $"{a.id}: socket order differs at {i}");
                }
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static int Verts(GeneratedBuilding b) { int n = 0; foreach (var m in b.Meshes) n += m.vertexCount; return n; }

        [Test]
        public void EveryRoomIsReachableFromTheEntrance()
        {
            var lib = Lib();
            foreach (var (a, seed) in Cases(lib, 20))
            {
                var p = FloorPlanner.Plan(a, seed, lib.kit);
                Assert.GreaterOrEqual(p.entryRoom, 0, $"{a.id}/{seed}: no entrance room");
                var adj = new Dictionary<int, List<int>>();
                foreach (var l in p.links)
                {
                    if (!adj.TryGetValue(l.x, out var la)) adj[l.x] = la = new List<int>();
                    if (!adj.TryGetValue(l.y, out var lb)) adj[l.y] = lb = new List<int>();
                    la.Add(l.y); lb.Add(l.x);
                }
                var seen = new HashSet<int> { p.entryRoom };
                var q = new Queue<int>(seen);
                while (q.Count > 0) { int r = q.Dequeue(); if (adj.TryGetValue(r, out var n)) foreach (int o in n) if (seen.Add(o)) q.Enqueue(o); }
                foreach (var room in p.rooms)
                    Assert.IsTrue(seen.Contains(room.index), $"{a.id}/{seed}: room {room.index} ({(room.type != null ? room.type.id : room.stair ? "stair" : "hall")}, floor {room.floor}) unreachable");
            }
        }

        [Test]
        public void ExteriorDoorAndOpeningsAreValid()
        {
            var lib = Lib();
            foreach (var (a, seed) in Cases(lib, 10))
            {
                var p = FloorPlanner.Plan(a, seed, lib.kit);
                int frontDoors = 0;
                foreach (var w in p.walls)
                    foreach (var o in w.openings)
                    {
                        Assert.GreaterOrEqual(o.offset - o.width * 0.5f, -1e-3f, $"{a.id}: opening starts before wall");
                        Assert.LessOrEqual(o.offset + o.width * 0.5f, w.Length + 1e-3f, $"{a.id}: opening exceeds wall");
                        if (o.kind != OpeningKind.Window) Assert.GreaterOrEqual(o.width, 0.9f, $"{a.id}: doorway too narrow");
                        if (w.exterior && w.floor == 0 && o.kind != OpeningKind.Window) frontDoors++;
                    }
                Assert.Greater(frontDoors, 0, $"{a.id}/{seed}: no exterior entrance");
            }
        }

        [Test]
        public void FurnitureStaysInsideRoomsAndClearOfDoorways()
        {
            var lib = Lib();
            foreach (var (a, seed) in Cases(lib, 10))
            {
                var p = FloorPlanner.Plan(a, seed, lib.kit);
                foreach (var f in p.furniture)
                {
                    var room = p.rooms[f.room];
                    var fr = new RectF(f.position.x - f.size.x * 0.5f, f.position.z - f.size.z * 0.5f, f.position.x + f.size.x * 0.5f, f.position.z + f.size.z * 0.5f);
                    Assert.IsTrue(room.rect.ContainsRect(fr), $"{a.id}/{seed}: {f.socketId} outside its room");
                    foreach (var w in p.walls)
                    {
                        if (w.floor != room.floor) continue;
                        foreach (var o in w.openings)
                        {
                            if (o.kind == OpeningKind.Window) continue;
                            Vector2 c = Vector2.Lerp(w.a, w.b, o.offset / w.Length);
                            var zone = w.AlongX ? new RectF(c.x - o.width * 0.5f, c.y - 0.8f, c.x + o.width * 0.5f, c.y + 0.8f)
                                                : new RectF(c.x - 0.8f, c.y - o.width * 0.5f, c.x + 0.8f, c.y + o.width * 0.5f);
                            Assert.IsFalse(fr.Overlaps(zone), $"{a.id}/{seed}: {f.socketId} blocks a doorway");
                        }
                    }
                }
            }
        }

        [Test]
        public void MultiStoreyBuildingsLinkEveryFloor()
        {
            var lib = Lib();
            foreach (var (a, seed) in Cases(lib, 10))
            {
                var p = FloorPlanner.Plan(a, seed, lib.kit);
                if (p.floors < 2) continue;
                Assert.IsTrue(p.hasStair, $"{a.id}: multi-storey without stairwell");
                for (int f = 1; f < p.floors; f++)
                {
                    bool linked = false;
                    foreach (var l in p.links)
                        if (p.rooms[l.x].stair && p.rooms[l.y].stair && p.rooms[l.x].floor == f - 1 && p.rooms[l.y].floor == f) linked = true;
                    Assert.IsTrue(linked, $"{a.id}/{seed}: floor {f} not linked by stairs");
                }
            }
        }
    }
}
