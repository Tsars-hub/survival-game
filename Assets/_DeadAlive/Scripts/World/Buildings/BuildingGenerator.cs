using System.Collections.Generic;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>Owns the runtime meshes of a generated building and frees them when destroyed.</summary>
    public class GeneratedBuilding : MonoBehaviour
    {
        public string ArchetypeId;
        public uint Seed;
        public int SocketCount;
        public readonly List<Mesh> Meshes = new List<Mesh>();

        private void OnDestroy()
        {
            foreach (var m in Meshes) if (m != null) Destroy(m);
            Meshes.Clear();
        }
    }

    /// <summary>
    /// Assembles a <see cref="BuildingPlan"/> into a GameObject: combined greybox meshes per material, box colliders,
    /// door/furniture socket prefabs (in deterministic order for stable IDs), switch-back ramps, roof and an LOD shell.
    /// </summary>
    public static class BuildingGenerator
    {
        private static MaterialPropertyBlock _mpb;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        public static GameObject Build(BuildingArchetype archetype, LotData lot, BuildingKit kit, Transform parent, out BuildingPlan plan)
        {
            plan = FloorPlanner.Plan(archetype, lot.seed, kit);
            var go = Assemble(plan, kit, parent);
            go.transform.position = lot.position;
            go.transform.rotation = Quaternion.Euler(0f, lot.yaw, 0f);
            return go;
        }

        public static GameObject Assemble(BuildingPlan p, BuildingKit kit, Transform parent)
        {
            int layer = LayerMask.NameToLayer("Building");
            if (layer < 0) layer = 0;
            var root = new GameObject($"Gen_{p.archetypeId}_{p.seed:X8}") { layer = layer };
            root.transform.SetParent(parent, false);
            var gb = root.AddComponent<GeneratedBuilding>();
            gb.ArchetypeId = p.archetypeId; gb.Seed = p.seed;

            var mk = new GreyboxMeshKit();
            float t = kit.wallThickness, slab = kit.slabThickness, fh = p.floorHeight;
            var fp = p.Footprint;
            float wallH = fh - slab;

            // Foundation + ground slab (extends below ground to hide terrain seams).
            mk.Box(GreyboxMeshKit.MatFloor, new Vector3(0f, (slab - kit.foundationDepth) * 0.5f, 0f), new Vector3(p.W, slab + kit.foundationDepth, p.D));

            // Upper slabs with a stairwell hole (landing kept at the arrival end).
            for (int f = 1; f < p.floors; f++)
            {
                float y = f * fh + slab * 0.5f;
                if (!p.hasStair) { mk.Box(GreyboxMeshKit.MatFloor, new Vector3(0f, y, 0f), new Vector3(p.W, slab, p.D)); continue; }
                var s = p.stair;
                SlabRect(mk, new RectF(s.x1, fp.z0, fp.x1, fp.z1), y, slab);
                if (s.z1 < fp.z1 - 0.01f) SlabRect(mk, new RectF(fp.x0, s.z1, s.x1, fp.z1), y, slab);
                bool landingTop = f % 2 == 1;
                SlabRect(mk, landingTop ? new RectF(s.x0, s.z1 - FloorPlanner.Landing, s.x1, s.z1) : new RectF(s.x0, s.z0, s.x1, s.z0 + FloorPlanner.Landing), y, slab);
            }

            // Walls with openings; corner posts close the exterior corners.
            foreach (var w in p.walls)
            {
                float y0 = w.floor * fh + slab;
                mk.Wall(GreyboxMeshKit.MatWall, w.a, w.b, y0, wallH, t, w.openings);
            }
            for (int f = 0; f < p.floors; f++)
            {
                float yc = f * fh + slab + wallH * 0.5f;
                foreach (var c in new[] { new Vector2(fp.x0, fp.z0), new Vector2(fp.x1, fp.z0), new Vector2(fp.x0, fp.z1), new Vector2(fp.x1, fp.z1) })
                    mk.Box(GreyboxMeshKit.MatWall, new Vector3(c.x, yc, c.y), new Vector3(t, wallH, t));
            }

            // Switch-back ramps between floors.
            if (p.hasStair) BuildStairs(mk, p, kit);

            // Roof.
            float top = p.floors * fh;
            mk.Box(GreyboxMeshKit.MatRoof, new Vector3(0f, top + slab * 0.5f, 0f), new Vector3(p.W + 0.3f, slab, p.D + 0.3f));
            if (p.roof == RoofStyle.Flat && p.parapet)
            {
                float ph = 0.8f, py = top + slab + ph * 0.5f;
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3(0f, py, fp.z0), new Vector3(p.W + 0.3f, ph, t));
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3(0f, py, fp.z1), new Vector3(p.W + 0.3f, ph, t));
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3(fp.x0, py, 0f), new Vector3(t, ph, p.D));
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3(fp.x1, py, 0f), new Vector3(t, ph, p.D));
            }
            else if (p.roof == RoofStyle.Gable) BuildGable(mk, p, top + slab);

            // Doors (in wall order) – instantiated before furniture so stable-ID order is deterministic.
            int sockets = 0;
            if (kit.door != null)
                foreach (var w in p.walls)
                    foreach (var o in w.openings)
                    {
                        if (o.kind != OpeningKind.Door) continue;
                        Vector2 dir = (w.b - w.a).normalized;
                        Vector2 c = w.a + dir * o.offset;
                        float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
                        var d = Object.Instantiate(kit.door, root.transform, false);
                        d.transform.localPosition = new Vector3(c.x, w.floor * fh + slab, c.y);
                        d.transform.localRotation = Quaternion.Euler(0f, yaw + 90f, 0f);
                        d.name = $"Door_{sockets}";
                        sockets++;
                    }

            // Furniture: prefabs (Gameplay objects) or greybox prop boxes.
            foreach (var f in p.furniture)
            {
                var e = kit.GetSocket(f.socketId);
                if (e == null) continue;
                if (e.prefab != null)
                {
                    var inst = Object.Instantiate(e.prefab, root.transform, false);
                    inst.transform.localPosition = f.position;
                    inst.transform.localRotation = Quaternion.Euler(0f, f.yaw, 0f);
                    inst.name = $"{e.id}_{sockets}";
                    sockets++;
                }
                else mk.Box(e.propSlot, f.position + Vector3.up * (e.size.y * 0.5f), new Vector3(f.size.x, e.size.y, f.size.z));
            }
            gb.SocketCount = sockets;

            // Emit geometry.
            var geo = new GameObject("Geometry") { layer = layer };
            geo.transform.SetParent(root.transform, false);
            var renderers = mk.Emit(geo.transform, kit.materials, layer, out var meshes);
            gb.Meshes.AddRange(meshes);
            _mpb ??= new MaterialPropertyBlock();
            foreach (var r in renderers)
                if (r.gameObject.name == $"Mesh_{GreyboxMeshKit.MatWall}") { _mpb.Clear(); _mpb.SetColor(BaseColor, p.wallColor); r.SetPropertyBlock(_mpb); }

            BuildLod(root, gb, p, kit, layer);
            return root;
        }

        private static void SlabRect(GreyboxMeshKit mk, RectF r, float y, float slab)
        {
            if (r.W < 0.01f || r.D < 0.01f) return;
            var c = r.Center;
            mk.Box(GreyboxMeshKit.MatFloor, new Vector3(c.x, y, c.y), new Vector3(r.W, slab, r.D));
        }

        private static void BuildStairs(GreyboxMeshKit mk, BuildingPlan p, BuildingKit kit)
        {
            var s = p.stair;
            float laneW = (s.W - kit.wallThickness) * 0.5f;
            float lx0 = s.x0 + kit.wallThickness * 0.5f;
            float zLow = s.z0 + FloorPlanner.Landing, zHigh = s.z1 - FloorPlanner.Landing;
            for (int f = 0; f < p.floors - 1; f++)
            {
                int lane = f % 2;
                float cx = lx0 + laneW * (lane + 0.5f);
                bool up = f % 2 == 0; // even floors climb towards +Z
                float yA = p.FloorY(f), yB = p.FloorY(f + 1);
                var a = new Vector3(cx, yA, up ? zLow : zHigh);
                var b = new Vector3(cx, yB, up ? zHigh : zLow);
                var mid = (a + b) * 0.5f;
                var dir = b - a;
                var rot = Quaternion.LookRotation(dir.normalized, Vector3.up);
                mk.Box(GreyboxMeshKit.MatFloor, mid - rot * new Vector3(0f, 0.075f, 0f), new Vector3(laneW - 0.05f, 0.15f, dir.magnitude + 0.3f), rot);
                // Lane divider below the ramp keeps players from walking under it.
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3(lx0 + laneW, (yA + yB) * 0.5f, (zLow + zHigh) * 0.5f), new Vector3(0.08f, yB - yA, zHigh - zLow), false);
            }
            // Top floor: railing across the unused lane at the landing edge.
            int topF = p.floors - 1;
            if (topF > 0)
            {
                int lane = topF % 2;
                bool landingTop = topF % 2 == 1;
                float edgeZ = landingTop ? zHigh : zLow;
                float cx = lx0 + laneW * (lane + 0.5f);
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3(cx, p.FloorY(topF) + 0.5f, edgeZ), new Vector3(laneW, 1.0f, 0.08f));
            }
        }

        private static void BuildGable(GreyboxMeshKit mk, BuildingPlan p, float baseY)
        {
            bool ridgeX = p.W >= p.D;
            float span = ridgeX ? p.D : p.W, length = (ridgeX ? p.W : p.D) + 0.5f;
            float rise = span * 0.3f, half = span * 0.5f + 0.25f;
            float slope = Mathf.Sqrt(half * half + rise * rise);
            float ang = Mathf.Atan2(rise, half) * Mathf.Rad2Deg;
            for (int side = -1; side <= 1; side += 2)
            {
                Quaternion rot; Vector3 c;
                // Each slope's outer (eave) edge is low and its inner edge meets the ridge.
                if (ridgeX) { rot = Quaternion.Euler(side * ang, 0f, 0f); c = new Vector3(0f, baseY + rise * 0.5f, side * half * 0.5f); }
                else { rot = Quaternion.Euler(0f, 0f, -side * ang); c = new Vector3(side * half * 0.5f, baseY + rise * 0.5f, 0f); }
                mk.Box(GreyboxMeshKit.MatRoof, c, ridgeX ? new Vector3(length, 0.15f, slope) : new Vector3(slope, 0.15f, length), rot);
            }
            // Gable ends.
            float e = (ridgeX ? p.W : p.D) * 0.5f;
            float s2 = span * 0.5f;
            for (int end = -1; end <= 1; end += 2)
            {
                if (ridgeX) mk.Triangle(GreyboxMeshKit.MatWall, new Vector3(end * e, baseY, -s2), new Vector3(end * e, baseY, s2), new Vector3(end * e, baseY + rise, 0f));
                else mk.Triangle(GreyboxMeshKit.MatWall, new Vector3(-s2, baseY, end * e), new Vector3(s2, baseY, end * e), new Vector3(0f, baseY + rise, end * e));
            }
        }

        private static void BuildLod(GameObject root, GeneratedBuilding gb, BuildingPlan p, BuildingKit kit, int layer)
        {
            var all = new List<Renderer>(root.GetComponentsInChildren<Renderer>(true));
            var shellKit = new GreyboxMeshKit();
            float h = p.floors * p.floorHeight + kit.slabThickness;
            shellKit.Box(GreyboxMeshKit.MatWall, new Vector3(0f, h * 0.5f, 0f), new Vector3(p.W, h, p.D), false);
            var shellMesh = shellKit.BuildMesh(GreyboxMeshKit.MatWall, "Shell");
            gb.Meshes.Add(shellMesh);
            var shell = new GameObject("LOD_Shell") { layer = layer };
            shell.transform.SetParent(root.transform, false);
            shell.AddComponent<MeshFilter>().sharedMesh = shellMesh;
            var sr = shell.AddComponent<MeshRenderer>();
            sr.sharedMaterial = kit.materials != null && kit.materials.Length > 0 ? kit.materials[GreyboxMeshKit.MatWall] : null;
            sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _mpb.Clear(); _mpb.SetColor(BaseColor, p.wallColor); sr.SetPropertyBlock(_mpb);

            var lod = root.AddComponent<LODGroup>();
            lod.SetLODs(new[]
            {
                new LOD(0.06f, all.ToArray()),
                new LOD(0.008f, new Renderer[] { sr })
            });
            lod.RecalculateBounds();
        }
    }
}
