using System.Collections.Generic;
using DeadAlive.Core;
using UnityEngine;

namespace DeadAlive.World
{
    public struct RectF
    {
        public float x0, z0, x1, z1;
        public RectF(float x0, float z0, float x1, float z1) { this.x0 = x0; this.z0 = z0; this.x1 = x1; this.z1 = z1; }
        public float W => x1 - x0;
        public float D => z1 - z0;
        public float Area => W * D;
        public Vector2 Center => new Vector2((x0 + x1) * 0.5f, (z0 + z1) * 0.5f);
        public RectF Inset(float d) => new RectF(x0 + d, z0 + d, x1 - d, z1 - d);
        public bool Overlaps(RectF o, float margin = 0f) => x0 < o.x1 + margin && o.x0 < x1 + margin && z0 < o.z1 + margin && o.z0 < z1 + margin;
        public bool ContainsRect(RectF o) => o.x0 >= x0 - 1e-3f && o.z0 >= z0 - 1e-3f && o.x1 <= x1 + 1e-3f && o.z1 <= z1 + 1e-3f;
    }

    public class PlannedRoom
    {
        public int index, floor;
        public RectF rect;
        public RoomType type;     // null = hallway/landing (no furniture)
        public bool stair;
    }

    public class PlannedWall
    {
        public int floor;
        public Vector2 a, b;      // always along +X or +Z
        public bool exterior;
        public int roomA = -1, roomB = -1;
        public readonly List<WallOpening> openings = new List<WallOpening>();
        public float Length => Vector2.Distance(a, b);
        public bool AlongX => Mathf.Abs(b.y - a.y) < 1e-4f;
    }

    public struct PlannedFurniture
    {
        public string socketId;
        public int room;
        public Vector3 position;   // local, at floor level
        public float yaw;          // multiples of 90
        public Vector3 size;       // rotated footprint size used for overlap
    }

    /// <summary>Complete, deterministic description of one generated building (no GameObjects).</summary>
    public class BuildingPlan
    {
        public string archetypeId;
        public uint seed;
        public float W, D, floorHeight, slabTop;
        public int floors;
        public bool hasStair;
        public RectF stair;
        public RoofStyle roof;
        public bool parapet;
        public Color wallColor;
        public int entryRoom = -1;
        public readonly List<PlannedRoom> rooms = new List<PlannedRoom>();
        public readonly List<PlannedWall> walls = new List<PlannedWall>();
        public readonly List<PlannedFurniture> furniture = new List<PlannedFurniture>();
        /// <summary>Room pairs joined by a door or doorway (same floor), plus stair links between floors.</summary>
        public readonly List<Vector2Int> links = new List<Vector2Int>();
        public RectF Footprint => new RectF(-W * 0.5f, -D * 0.5f, W * 0.5f, D * 0.5f);
        public float FloorY(int floor) => floor * floorHeight + slabTop;
        public float StairDepth => stair.D;
    }

    /// <summary>
    /// Plans buildings from <see cref="BuildingArchetype"/>s: weighted recursive room split, switch-back stairwell,
    /// walls from room adjacency, a door spanning tree from the entrance, windows and wall-aligned furnishing.
    /// Pure and deterministic from (archetype, seed) – safe for tests and worker threads.
    /// </summary>
    public static class FloorPlanner
    {
        public const float StairWidth = 3.2f, StairDepthDefault = 6.8f, Landing = 1.2f, MinRoomDim = 2.2f;

        public static BuildingPlan Plan(BuildingArchetype a, uint seed, BuildingKit kit)
        {
            var rng = new DeterministicRandom(StableHash.Combine(seed, 0xB01D1u));
            float doorW = kit != null ? kit.doorWidth : 1f, doorH = kit != null ? kit.doorHeight : 2.1f;
            var p = new BuildingPlan
            {
                archetypeId = a.id, seed = seed,
                W = Snap(rng.Range(a.widthRange.x, a.widthRange.y)),
                D = Snap(rng.Range(a.depthRange.x, a.depthRange.y)),
                floorHeight = a.floorHeight, slabTop = kit != null ? kit.slabThickness : 0.2f,
                floors = rng.Range(a.floors.x, a.floors.y + 1),
                roof = a.roof, parapet = a.parapet,
                wallColor = a.wallColors != null && a.wallColors.Length > 0 ? a.wallColors[rng.Range(0, a.wallColors.Length)] : Color.gray
            };
            var fp = p.Footprint;

            // Stairwell (back-left corner) for multi-storey buildings.
            if (p.floors > 1)
            {
                if (p.W < StairWidth + MinRoomDim * 2f || p.D < StairDepthDefault) p.floors = 1;
                else
                {
                    float depth = p.D - StairDepthDefault < 2.4f ? p.D : StairDepthDefault;
                    p.hasStair = true;
                    p.stair = new RectF(fp.x0, fp.z0, fp.x0 + StairWidth, fp.z0 + depth);
                }
            }

            for (int f = 0; f < p.floors; f++) PlanFloor(p, a, f, ref rng);
            BuildWalls(p);
            PlaceDoors(p, a, doorW, doorH, kit, ref rng);
            PlaceWindows(p, a, ref rng);
            if (kit != null) Furnish(p, kit, ref rng);
            return p;
        }

        private static float Snap(float v) => Mathf.Round(v * 10f) / 10f;

        #region Rooms
        private static List<RoomSpec> SpecsFor(BuildingArchetype a, int floor)
        {
            var list = new List<RoomSpec>();
            if (a.program == null) return list;
            foreach (var s in a.program) if (s.floor == floor || (s.floor < 0 && floor == 0)) list.Add(s);
            if (list.Count == 0 && floor > 0)
            {
                // Repeat the highest authored upper floor (apartments, hotels).
                int best = -1;
                foreach (var s in a.program) if (s.floor > 0 && s.floor <= floor) best = Mathf.Max(best, s.floor);
                if (best > 0) foreach (var s in a.program) if (s.floor == best) list.Add(s);
            }
            return list;
        }

        private static void PlanFloor(BuildingPlan p, BuildingArchetype a, int f, ref DeterministicRandom rng)
        {
            var fp = p.Footprint;
            var specs = SpecsFor(a, f);
            var areas = new List<RectF>();
            if (p.hasStair)
            {
                p.rooms.Add(new PlannedRoom { index = p.rooms.Count, floor = f, rect = p.stair, stair = true });
                areas.Add(new RectF(p.stair.x1, fp.z0, fp.x1, fp.z1));
                if (p.stair.z1 < fp.z1 - 0.01f)
                    p.rooms.Add(new PlannedRoom { index = p.rooms.Count, floor = f, rect = new RectF(fp.x0, p.stair.z1, p.stair.x1, fp.z1) });
            }
            else areas.Add(fp);

            if (specs.Count == 0) specs.Add(new RoomSpec { weight = 1f });
            Partition(p, f, areas[0], specs, ref rng);
        }

        /// <summary>Recursive weighted split: groups specs into two halves of similar weight and splits the rect proportionally.</summary>
        private static void Partition(BuildingPlan p, int f, RectF r, List<RoomSpec> specs, ref DeterministicRandom rng)
        {
            if (specs.Count == 1) { AddRoom(p, f, r, specs[0].type); return; }
            var sorted = new List<RoomSpec>(specs);
            sorted.Sort((x, y) => W(y).CompareTo(W(x)));
            var g1 = new List<RoomSpec>(); var g2 = new List<RoomSpec>();
            float s1 = 0f, s2 = 0f;
            foreach (var s in sorted) { if (s1 <= s2) { g1.Add(s); s1 += W(s); } else { g2.Add(s); s2 += W(s); } }
            float ratio = s1 / Mathf.Max(0.001f, s1 + s2);
            ratio = Mathf.Clamp(ratio + rng.Range(-0.05f, 0.05f), 0.2f, 0.8f);

            bool splitX = r.W >= r.D;
            float len = splitX ? r.W : r.D;
            float cut = Snap(len * ratio);
            if (cut < MinRoomDim || len - cut < MinRoomDim)
            {
                // Try the other axis, then give up and merge into one room (largest spec wins; required specs first).
                splitX = !splitX;
                len = splitX ? r.W : r.D;
                cut = Snap(len * ratio);
                if (cut < MinRoomDim || len - cut < MinRoomDim)
                {
                    RoomSpec keep = sorted[0];
                    foreach (var s in sorted) if (s.required) { keep = s; break; }
                    AddRoom(p, f, r, keep.type);
                    return;
                }
            }
            // g1 (the larger-weight group) gets the front (+Z) part on depth splits so living spaces face the street.
            RectF r1, r2;
            if (splitX) { r1 = new RectF(r.x0, r.z0, r.x0 + cut, r.z1); r2 = new RectF(r.x0 + cut, r.z0, r.x1, r.z1); }
            else { r1 = new RectF(r.x0, r.z1 - cut, r.x1, r.z1); r2 = new RectF(r.x0, r.z0, r.x1, r.z1 - cut); }
            Partition(p, f, r1, g1, ref rng);
            Partition(p, f, r2, g2, ref rng);
        }

        private static float W(RoomSpec s) => s.weight > 0f ? s.weight : Mathf.Max(1f, s.minArea);

        private static void AddRoom(BuildingPlan p, int f, RectF r, RoomType t) =>
            p.rooms.Add(new PlannedRoom { index = p.rooms.Count, floor = f, rect = r, type = t });
        #endregion

        #region Walls
        private static void BuildWalls(BuildingPlan p)
        {
            var fp = p.Footprint;
            const float eps = 0.01f;
            foreach (var r in p.rooms)
            {
                var q = r.rect;
                if (Mathf.Abs(q.z0 - fp.z0) < eps) AddWall(p, r.floor, new Vector2(q.x0, q.z0), new Vector2(q.x1, q.z0), true, r.index, -1);
                if (Mathf.Abs(q.z1 - fp.z1) < eps) AddWall(p, r.floor, new Vector2(q.x0, q.z1), new Vector2(q.x1, q.z1), true, r.index, -1);
                if (Mathf.Abs(q.x0 - fp.x0) < eps) AddWall(p, r.floor, new Vector2(q.x0, q.z0), new Vector2(q.x0, q.z1), true, r.index, -1);
                if (Mathf.Abs(q.x1 - fp.x1) < eps) AddWall(p, r.floor, new Vector2(q.x1, q.z0), new Vector2(q.x1, q.z1), true, r.index, -1);
            }
            for (int i = 0; i < p.rooms.Count; i++)
                for (int j = i + 1; j < p.rooms.Count; j++)
                {
                    var A = p.rooms[i]; var B = p.rooms[j];
                    if (A.floor != B.floor) continue;
                    var a = A.rect; var b = B.rect;
                    if (Mathf.Abs(a.x1 - b.x0) < eps || Mathf.Abs(b.x1 - a.x0) < eps)
                    {
                        float x = Mathf.Abs(a.x1 - b.x0) < eps ? a.x1 : a.x0;
                        float lo = Mathf.Max(a.z0, b.z0), hi = Mathf.Min(a.z1, b.z1);
                        if (hi - lo > 0.3f) AddWall(p, A.floor, new Vector2(x, lo), new Vector2(x, hi), false, i, j);
                    }
                    else if (Mathf.Abs(a.z1 - b.z0) < eps || Mathf.Abs(b.z1 - a.z0) < eps)
                    {
                        float z = Mathf.Abs(a.z1 - b.z0) < eps ? a.z1 : a.z0;
                        float lo = Mathf.Max(a.x0, b.x0), hi = Mathf.Min(a.x1, b.x1);
                        if (hi - lo > 0.3f) AddWall(p, A.floor, new Vector2(lo, z), new Vector2(hi, z), false, i, j);
                    }
                }
        }

        private static void AddWall(BuildingPlan p, int floor, Vector2 a, Vector2 b, bool exterior, int ra, int rb) =>
            p.walls.Add(new PlannedWall { floor = floor, a = a, b = b, exterior = exterior, roomA = ra, roomB = rb });
        #endregion

        #region Doors
        private static void PlaceDoors(BuildingPlan p, BuildingArchetype a, float doorW, float doorH, BuildingKit kit, ref DeterministicRandom rng)
        {
            var fp = p.Footprint;
            float interiorChance = kit != null ? kit.interiorDoorChance : 0.75f;
            for (int f = 0; f < p.floors; f++)
            {
                // Root: entrance room on the ground floor, stair landing above.
                int root = -1;
                if (f == 0)
                {
                    float best = -1f;
                    foreach (var r in p.rooms)
                        if (r.floor == 0 && !r.stair && Mathf.Abs(r.rect.z1 - fp.z1) < 0.01f && r.rect.W > best) { best = r.rect.W; root = r.index; }
                    p.entryRoom = root;
                }
                else foreach (var r in p.rooms) if (r.floor == f && r.stair) root = r.index;
                if (root < 0) foreach (var r in p.rooms) if (r.floor == f) { root = r.index; break; }

                // Stair door at this floor's landing end, on a wall shared with a non-stair room.
                if (p.hasStair) PlaceStairDoor(p, f, doorW, doorH);

                // Spanning tree over non-stair rooms from the root (the stairwell connects through its own door).
                var visited = new HashSet<int> { root };
                if (IsStair(p, root))
                    foreach (var w in p.walls)
                        if (w.floor == f && !w.exterior && w.openings.Count > 0 && (w.roomA == root || w.roomB == root)) visited.Add(w.roomA == root ? w.roomB : w.roomA);
                var queue = new Queue<int>(visited);
                while (queue.Count > 0)
                {
                    int r = queue.Dequeue();
                    foreach (var w in p.walls)
                    {
                        if (w.floor != f || w.exterior || (w.roomA != r && w.roomB != r)) continue;
                        int o = w.roomA == r ? w.roomB : w.roomA;
                        if (visited.Contains(o) || IsStair(p, o) || IsStair(p, r)) continue;
                        if (w.Length < doorW + 0.6f) continue;
                        bool leaf = rng.Chance(interiorChance);
                        AddOpening(w, w.Length * 0.5f + rng.Range(-0.2f, 0.2f) * (w.Length - doorW - 0.6f), doorW, doorH, 0f, leaf ? OpeningKind.Door : OpeningKind.Gap);
                        p.links.Add(new Vector2Int(r, o));
                        visited.Add(o);
                        queue.Enqueue(o);
                    }
                }
                // Fallback for rooms that could not be reached through long-enough walls.
                foreach (var room in p.rooms)
                {
                    if (room.floor != f || visited.Contains(room.index) || room.stair) continue;
                    PlannedWall bestWall = null;
                    foreach (var w in p.walls)
                        if (w.floor == f && !w.exterior && (w.roomA == room.index || w.roomB == room.index) && (bestWall == null || w.Length > bestWall.Length)
                            && visited.Contains(w.roomA == room.index ? w.roomB : w.roomA)) bestWall = w;
                    if (bestWall != null && bestWall.Length >= 0.9f)
                    {
                        AddOpening(bestWall, bestWall.Length * 0.5f, Mathf.Min(doorW, bestWall.Length - 0.1f), doorH, 0f, OpeningKind.Gap);
                        p.links.Add(new Vector2Int(bestWall.roomA, bestWall.roomB));
                        visited.Add(room.index);
                    }
                }
                // A few extra doorways create loops.
                foreach (var w in p.walls)
                {
                    if (w.floor != f || w.exterior || w.openings.Count > 0 || IsStair(p, w.roomA) || IsStair(p, w.roomB)) continue;
                    if (w.Length < doorW + 0.8f || !rng.Chance(0.15f)) continue;
                    AddOpening(w, w.Length * 0.5f, doorW, doorH, 0f, OpeningKind.Gap);
                    p.links.Add(new Vector2Int(w.roomA, w.roomB));
                }
                if (f > 0) // stair link between floors
                {
                    int below = -1, here = -1;
                    foreach (var r in p.rooms) { if (r.stair && r.floor == f - 1) below = r.index; if (r.stair && r.floor == f) here = r.index; }
                    if (below >= 0 && here >= 0) p.links.Add(new Vector2Int(below, here));
                }
            }

            // Exterior doors (ground floor).
            if (p.entryRoom >= 0)
            {
                var front = LongestExterior(p, p.entryRoom, w => Mathf.Abs(w.a.y - fp.z1) < 0.01f && w.AlongX);
                if (front != null)
                {
                    float len = front.Length;
                    if (a.wideFrontDoor && len >= 4.4f)
                    {
                        float gw = Mathf.Min(3.6f, len - 1.6f);
                        AddOpening(front, len * 0.5f, gw, Mathf.Min(3.0f, p.floorHeight - 0.4f), 0f, OpeningKind.Gap);
                        if (len >= gw + doorW + 2.2f) AddOpening(front, len * 0.5f + gw * 0.5f + 0.6f + doorW * 0.5f, doorW, doorH, 0f, OpeningKind.Door);
                    }
                    else AddOpening(front, Mathf.Clamp(len * 0.5f + rng.Range(-0.15f, 0.15f) * len, doorW * 0.5f + 0.5f, len - doorW * 0.5f - 0.5f), doorW, doorH, 0f, OpeningKind.Door);
                }
            }
            if (rng.Chance(a.backDoorChance))
            {
                foreach (var r in p.rooms)
                {
                    if (r.floor != 0 || r.stair || r.index == p.entryRoom) continue;
                    var back = LongestExterior(p, r.index, w => Mathf.Abs(w.a.y - fp.z0) < 0.01f && w.AlongX && w.Length >= doorW + 1.2f);
                    if (back == null) continue;
                    AddOpening(back, back.Length * 0.5f, doorW, doorH, 0f, OpeningKind.Door);
                    break;
                }
            }
        }

        private static void PlaceStairDoor(BuildingPlan p, int f, float doorW, float doorH)
        {
            int stairRoom = -1;
            foreach (var r in p.rooms) if (r.stair && r.floor == f) stairRoom = r.index;
            if (stairRoom < 0) return;
            float zDoor = f % 2 == 0 ? p.stair.z0 + Landing * 0.5f + 0.15f : p.stair.z1 - Landing * 0.5f - 0.15f;
            // Wall on x = stair.x1 between the stair and a room covering zDoor.
            foreach (var w in p.walls)
            {
                if (w.floor != f || w.exterior || (w.roomA != stairRoom && w.roomB != stairRoom) || w.AlongX) continue;
                if (Mathf.Abs(w.a.x - p.stair.x1) > 0.01f) continue;
                if (zDoor < w.a.y + doorW * 0.5f + 0.1f || zDoor > w.b.y - doorW * 0.5f - 0.1f)
                {
                    if (w.Length < doorW + 0.2f || zDoor < w.a.y || zDoor > w.b.y) continue;
                    zDoor = Mathf.Clamp(zDoor, w.a.y + doorW * 0.5f + 0.1f, w.b.y - doorW * 0.5f - 0.1f);
                }
                AddOpening(w, zDoor - w.a.y, doorW, doorH, 0f, OpeningKind.Gap);
                p.links.Add(new Vector2Int(w.roomA, w.roomB));
                return;
            }
            // Fallback: the longest stair-adjacent wall on x = stair.x1.
            PlannedWall best = null;
            foreach (var w in p.walls)
                if (w.floor == f && !w.exterior && (w.roomA == stairRoom || w.roomB == stairRoom) && !w.AlongX && (best == null || w.Length > best.Length)) best = w;
            if (best != null && best.Length >= doorW + 0.2f)
            {
                AddOpening(best, best.Length * 0.5f, doorW, doorH, 0f, OpeningKind.Gap);
                p.links.Add(new Vector2Int(best.roomA, best.roomB));
            }
        }

        private static bool IsStair(BuildingPlan p, int room) => room >= 0 && p.rooms[room].stair;

        private static PlannedWall LongestExterior(BuildingPlan p, int room, System.Func<PlannedWall, bool> filter)
        {
            PlannedWall best = null;
            foreach (var w in p.walls)
                if (w.exterior && w.roomA == room && filter(w) && (best == null || w.Length > best.Length)) best = w;
            return best;
        }

        private static void AddOpening(PlannedWall w, float offset, float width, float height, float sill, OpeningKind kind) =>
            w.openings.Add(new WallOpening { offset = Mathf.Clamp(offset, width * 0.5f, w.Length - width * 0.5f), width = width, height = height, sill = sill, kind = kind });
        #endregion

        #region Windows
        private static void PlaceWindows(BuildingPlan p, BuildingArchetype a, ref DeterministicRandom rng)
        {
            foreach (var w in p.walls)
            {
                if (!w.exterior || IsStair(p, w.roomA)) continue;
                var room = p.rooms[w.roomA];
                string rid = room.type != null ? room.type.id : "";
                bool small = rid == "Bathroom" || rid == "Storage" || rid == "Utility" || rid == "Vault";
                bool shop = rid == "ShopFloor" || rid == "Restaurant" || rid == "Lobby";
                float width = shop && room.floor == 0 ? 2.4f : small ? 0.7f : 1.2f;
                int n = Mathf.FloorToInt(w.Length * a.windowDensity / 10f);
                if (small) n = Mathf.Min(n, 1);
                if (n == 0 && w.Length > 2.6f && !small && rng.Chance(0.5f)) n = 1;
                for (int i = 0; i < n; i++)
                {
                    float off = (i + 0.5f) * w.Length / n;
                    if (off < width * 0.5f + 0.5f || off > w.Length - width * 0.5f - 0.5f) continue;
                    bool clash = false;
                    foreach (var o in w.openings) if (Mathf.Abs(o.offset - off) < (o.width + width) * 0.5f + 0.4f) { clash = true; break; }
                    if (clash) continue;
                    w.openings.Add(new WallOpening { offset = off, width = width, height = small ? 0.6f : 1.2f, sill = small ? 1.4f : (shop ? 0.5f : 0.9f), kind = OpeningKind.Window });
                }
            }
        }
        #endregion

        #region Furniture
        private static void Furnish(BuildingPlan p, BuildingKit kit, ref DeterministicRandom rng)
        {
            float t = kit.wallThickness * 0.5f + 0.05f;
            foreach (var room in p.rooms)
            {
                if (room.type == null || room.type.furniture == null || room.stair) continue;
                var inner = room.rect.Inset(t);
                var blocked = new List<RectF>();
                // Door clearance zones (both sides of every doorway touching this room).
                foreach (var w in p.walls)
                {
                    if (w.floor != room.floor || (w.roomA != room.index && w.roomB != room.index)) continue;
                    foreach (var o in w.openings)
                    {
                        if (o.kind == OpeningKind.Window) continue;
                        Vector2 c = Vector2.Lerp(w.a, w.b, o.offset / w.Length);
                        float hw = o.width * 0.5f + 0.4f, depth = 1.4f;
                        blocked.Add(w.AlongX ? new RectF(c.x - hw, c.y - depth, c.x + hw, c.y + depth) : new RectF(c.x - depth, c.y - hw, c.x + depth, c.y + hw));
                    }
                }
                foreach (var rule in room.type.furniture)
                {
                    var entry = kit.GetSocket(rule.socketId);
                    if (entry == null) continue;
                    int count = rng.Range(rule.count.x, rule.count.y + 1);
                    for (int k = 0; k < count; k++)
                    {
                        for (int attempt = 0; attempt < 16; attempt++)
                        {
                            if (TryPlace(room, inner, entry, rule.againstWall, blocked, p, ref rng, out var pf)) { p.furniture.Add(pf); break; }
                        }
                    }
                }
            }
        }

        private static bool TryPlace(PlannedRoom room, RectF inner, SocketEntry e, bool againstWall, List<RectF> blocked, BuildingPlan p, ref DeterministicRandom rng, out PlannedFurniture pf)
        {
            pf = default;
            float sx = e.size.x, sz = e.size.z;
            Vector2 c; float yaw; RectF fr;
            if (againstWall)
            {
                int side = rng.Range(0, 4);
                bool alongX = side < 2;
                float span = alongX ? inner.W : inner.D;
                if (span < sx + 0.1f) return false;
                float u = rng.Range(sx * 0.5f, span - sx * 0.5f);
                switch (side)
                {
                    case 0: c = new Vector2(inner.x0 + u, inner.z0 + sz * 0.5f); yaw = 0f; break;     // back wall, facing +Z
                    case 1: c = new Vector2(inner.x0 + u, inner.z1 - sz * 0.5f); yaw = 180f; break;   // front wall, facing -Z
                    case 2: c = new Vector2(inner.x0 + sz * 0.5f, inner.z0 + u); yaw = 90f; break;    // left wall, facing +X
                    default: c = new Vector2(inner.x1 - sz * 0.5f, inner.z0 + u); yaw = 270f; break;  // right wall, facing -X
                }
                if (alongX) fr = new RectF(c.x - sx * 0.5f, c.y - sz * 0.5f, c.x + sx * 0.5f, c.y + sz * 0.5f);
                else fr = new RectF(c.x - sz * 0.5f, c.y - sx * 0.5f, c.x + sz * 0.5f, c.y + sx * 0.5f);
            }
            else
            {
                var core = inner.Inset(0.9f);
                if (core.W < sx || core.D < sz) return false;
                yaw = rng.Range(0, 4) * 90f;
                bool rotated = Mathf.Abs(Mathf.Repeat(yaw, 180f) - 90f) < 1f;
                float hx = (rotated ? sz : sx) * 0.5f, hz = (rotated ? sx : sz) * 0.5f;
                if (core.W < hx * 2f || core.D < hz * 2f) return false;
                c = new Vector2(rng.Range(core.x0 + hx, core.x1 - hx), rng.Range(core.z0 + hz, core.z1 - hz));
                fr = new RectF(c.x - hx, c.y - hz, c.x + hx, c.y + hz);
            }
            if (!inner.ContainsRect(fr)) return false;
            foreach (var b in blocked) if (fr.Overlaps(b)) return false;
            foreach (var other in p.furniture)
            {
                if (other.room != room.index) continue;
                var or = new RectF(other.position.x - other.size.x * 0.5f, other.position.z - other.size.z * 0.5f, other.position.x + other.size.x * 0.5f, other.position.z + other.size.z * 0.5f);
                if (fr.Overlaps(or, 0.1f)) return false;
            }
            // Keep the stairwell clear.
            if (p.hasStair && fr.Overlaps(p.stair, 0.2f)) return false;
            pf = new PlannedFurniture
            {
                socketId = e.id, room = room.index, yaw = yaw,
                position = new Vector3(c.x, p.FloorY(room.floor), c.y),
                size = new Vector3(fr.W, e.size.y, fr.D)
            };
            return true;
        }
        #endregion
    }
}
