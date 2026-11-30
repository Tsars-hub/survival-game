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

            // Foundation + ground slab per footprint part (extends below ground to hide terrain seams).
            foreach (var part in Parts(p))
            {
                var pc = part.Center;
                mk.Box(GreyboxMeshKit.MatFloor, new Vector3(pc.x, (slab - kit.foundationDepth) * 0.5f, pc.y), new Vector3(part.W, slab + kit.foundationDepth, part.D));
            }

            // Upper slabs with a stairwell hole in the main part (landing kept at the arrival end).
            var main = p.Main;
            for (int f = 1; f < p.floors; f++)
            {
                float y = f * fh + slab * 0.5f;
                for (int i = 1; i < p.parts.Count; i++) SlabRect(mk, p.parts[i], y, slab);
                if (!p.hasStair) { var mc = main.Center; mk.Box(GreyboxMeshKit.MatFloor, new Vector3(mc.x, y, mc.y), new Vector3(main.W, slab, main.D)); continue; }
                var s = p.stair;
                SlabRect(mk, new RectF(s.x1, main.z0, main.x1, main.z1), y, slab);
                if (s.z1 < main.z1 - 0.01f) SlabRect(mk, new RectF(main.x0, s.z1, s.x1, main.z1), y, slab);
                if (s.z0 > main.z0 + 0.01f) SlabRect(mk, new RectF(main.x0, main.z0, s.x1, s.z0), y, slab);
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
                foreach (var q in Parts(p))
                    foreach (var c in new[] { new Vector2(q.x0, q.z0), new Vector2(q.x1, q.z0), new Vector2(q.x0, q.z1), new Vector2(q.x1, q.z1) })
                        mk.Box(GreyboxMeshKit.MatWall, new Vector3(c.x, yc, c.y), new Vector3(t, wallH, t));
            }

            // Switch-back ramps between floors.
            if (p.hasStair) BuildStairs(mk, p, kit);

            // Roof (per footprint part).
            float top = p.floors * fh;
            foreach (var q in Parts(p))
            {
                var qc = q.Center;
                mk.Box(GreyboxMeshKit.MatRoof, new Vector3(qc.x, top + slab * 0.5f, qc.y), new Vector3(q.W + 0.3f, slab, q.D + 0.3f));
                if (p.roof == RoofStyle.Flat && p.parapet)
                {
                    float ph = 0.8f, py = top + slab + ph * 0.5f;
                    mk.Box(GreyboxMeshKit.MatTrim, new Vector3(qc.x, py, q.z0), new Vector3(q.W + 0.3f, ph, t));
                    mk.Box(GreyboxMeshKit.MatTrim, new Vector3(qc.x, py, q.z1), new Vector3(q.W + 0.3f, ph, t));
                    mk.Box(GreyboxMeshKit.MatTrim, new Vector3(q.x0, py, qc.y), new Vector3(t, ph, q.D));
                    mk.Box(GreyboxMeshKit.MatTrim, new Vector3(q.x1, py, qc.y), new Vector3(t, ph, q.D));
                }
                else if (p.roof == RoofStyle.Gable) BuildGable(mk, q, top + slab);
                else if (p.roof == RoofStyle.Hip) BuildHip(mk, q, top + slab);
                else if (p.roof == RoofStyle.Sawtooth) BuildSawtooth(mk, q, top + slab);
            }
            if (p.trusses) BuildTrusses(mk, p, top);
            BuildDressing(mk, p, kit);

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
                        bool locked = (w.roomA >= 0 && p.rooms[w.roomA].Locked) || (w.roomB >= 0 && p.rooms[w.roomB].Locked);
                        var d = Object.Instantiate(locked && kit.lockedDoor != null ? kit.lockedDoor : kit.door, root.transform, false);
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

        private static List<RectF> Parts(BuildingPlan p)
        {
            if (p.parts.Count > 0) return p.parts;
            return new List<RectF> { p.Footprint };
        }

        /// <summary>Hip roof: two sloped trapezoids along the long axis + two triangular ends (double-sided greybox).</summary>
        private static void BuildHip(GreyboxMeshKit mk, RectF q, float baseY)
        {
            var c = q.Center;
            bool ridgeX = q.W >= q.D;
            float span = ridgeX ? q.D : q.W, len = ridgeX ? q.W : q.D;
            float half = span * 0.5f + 0.25f, rise = span * 0.3f, ridgeHalf = Mathf.Max(0f, len * 0.5f - half);
            Vector3 P(float along, float across, float y) => ridgeX ? new Vector3(c.x + along, y, c.y + across) : new Vector3(c.x + across, y, c.y + along);
            float e = len * 0.5f + 0.25f;
            Vector3 r0 = P(-ridgeHalf, 0f, baseY + rise), r1 = P(ridgeHalf, 0f, baseY + rise);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 a = P(-e, side * half, baseY), b = P(e, side * half, baseY);
                mk.Triangle(GreyboxMeshKit.MatRoof, a, b, r1);
                mk.Triangle(GreyboxMeshKit.MatRoof, a, r1, r0);
                // Ends
                Vector3 ea = P(side * e, -half, baseY), eb = P(side * e, half, baseY);
                mk.Triangle(GreyboxMeshKit.MatRoof, ea, eb, side < 0 ? r0 : r1);
            }
        }

        /// <summary>Factory sawtooth: repeated sloped roof strips with vertical glazing facing -X.</summary>
        private static void BuildSawtooth(GreyboxMeshKit mk, RectF q, float baseY)
        {
            const float tooth = 6f, rise = 2.2f;
            int n = Mathf.Max(1, Mathf.RoundToInt(q.W / tooth));
            float w = q.W / n, slope = Mathf.Sqrt(w * w + rise * rise), ang = Mathf.Atan2(rise, w) * Mathf.Rad2Deg;
            for (int i = 0; i < n; i++)
            {
                float x0 = q.x0 + i * w;
                // Slope rises towards +X; glazing on the high side.
                mk.Box(GreyboxMeshKit.MatRoof, new Vector3(x0 + w * 0.5f, baseY + rise * 0.5f, q.Center.y), new Vector3(slope, 0.15f, q.D + 0.3f), Quaternion.Euler(0f, 0f, ang), false);
                mk.Box(GreyboxMeshKit.MatGlass, new Vector3(x0 + w - 0.05f, baseY + rise * 0.5f, q.Center.y), new Vector3(0.08f, rise, q.D), false);
            }
        }

        /// <summary>Exposed steel trusses in tall open halls (no colliders).</summary>
        private static void BuildTrusses(GreyboxMeshKit mk, BuildingPlan p, float top)
        {
            foreach (var q in Parts(p))
            {
                bool spanX = q.W <= q.D; // beams cross the short span
                float span = spanX ? q.W : q.D, len = spanX ? q.D : q.W;
                int n = Mathf.Max(1, Mathf.FloorToInt(len / 6f));
                var c = q.Center;
                for (int i = 1; i < n; i++)
                {
                    float along = (spanX ? q.z0 : q.x0) + len * i / n;
                    Vector3 mid = spanX ? new Vector3(c.x, top - 0.45f, along) : new Vector3(along, top - 0.45f, c.y);
                    Vector3 size = spanX ? new Vector3(span - 0.3f, 0.35f, 0.2f) : new Vector3(0.2f, 0.35f, span - 0.3f);
                    mk.Box(GreyboxMeshKit.MatMetal, mid, size, false);
                    mk.Box(GreyboxMeshKit.MatMetal, mid + Vector3.down * 1.0f, spanX ? new Vector3(span * 0.6f, 0.15f, 0.15f) : new Vector3(0.15f, 0.15f, span * 0.6f), false);
                    mk.Box(GreyboxMeshKit.MatMetal, mid + Vector3.down * 0.5f, new Vector3(0.15f, 1.0f, 0.15f), false);
                }
            }
        }

        /// <summary>Porch (front), decorative balconies (upper floors, front), fire escape (right side), yard fence.</summary>
        private static void BuildDressing(GreyboxMeshKit mk, BuildingPlan p, BuildingKit kit)
        {
            var m = p.Main;
            var c = m.Center;
            float slab = kit.slabThickness, fh = p.floorHeight;
            if (p.porch)
            {
                float pw = Mathf.Min(m.W - 1f, Mathf.Max(3f, m.W * 0.6f)), pd = 2.2f;
                float pz = m.z1 + pd * 0.5f;
                mk.Box(GreyboxMeshKit.MatFloor, new Vector3(c.x, slab * 0.5f - 0.1f, pz), new Vector3(pw, slab + 0.2f, pd));
                float ry = Mathf.Min(fh, 2.7f);
                foreach (float sx in new[] { -1f, 1f })
                    mk.Box(GreyboxMeshKit.MatTrim, new Vector3(c.x + sx * (pw * 0.5f - 0.1f), slab + ry * 0.5f, m.z1 + pd - 0.1f), new Vector3(0.15f, ry, 0.15f));
                mk.Box(GreyboxMeshKit.MatRoof, new Vector3(c.x, slab + ry + 0.06f, pz), new Vector3(pw + 0.3f, 0.12f, pd + 0.2f), false);
            }
            if (p.balconies && p.floors > 1)
            {
                int n = Mathf.Max(1, Mathf.FloorToInt(m.W / 6f));
                for (int f = 1; f < p.floors; f++)
                    for (int i = 0; i < n; i++)
                    {
                        float bx = m.x0 + m.W * (i + 0.5f) / n, y = f * fh + slab * 0.5f;
                        mk.Box(GreyboxMeshKit.MatFloor, new Vector3(bx, y, m.z1 + 0.6f), new Vector3(2.6f, slab, 1.2f), false);
                        mk.Box(GreyboxMeshKit.MatMetal, new Vector3(bx, y + 0.55f, m.z1 + 1.15f), new Vector3(2.6f, 0.9f, 0.06f), false);
                    }
            }
            if (p.fireEscape && p.floors > 1)
            {
                float x = m.x1 + 0.7f, z = c.y;
                for (int f = 1; f < p.floors; f++)
                {
                    float y = f * fh + slab * 0.5f;
                    mk.Box(GreyboxMeshKit.MatMetal, new Vector3(x, y, z), new Vector3(1.3f, 0.1f, 3.2f), false);
                    mk.Box(GreyboxMeshKit.MatMetal, new Vector3(x + 0.6f, y + 0.5f, z), new Vector3(0.05f, 1f, 3.2f), false);
                    // Ladder down to the platform below (or towards the ground).
                    float y0 = f == 1 ? 2.2f : y - fh;
                    mk.Box(GreyboxMeshKit.MatMetal, new Vector3(x + 0.3f, (y0 + y) * 0.5f, z + 1.2f), new Vector3(0.5f, y - y0, 0.06f), false);
                }
            }
            if (p.fence)
            {
                var fp = p.Footprint;
                float x0 = fp.x0 - 1.6f, x1 = fp.x1 + 1.6f, z0 = fp.z0 - 2.4f, z1 = fp.z1 + 2.4f, h = 1.0f, th = 0.08f;
                float gate = 1.6f, gx0 = c.x - gate * 0.5f, gx1 = c.x + gate * 0.5f;
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3((x0 + gx0) * 0.5f, h * 0.5f, z1), new Vector3(gx0 - x0, h, th));
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3((gx1 + x1) * 0.5f, h * 0.5f, z1), new Vector3(x1 - gx1, h, th));
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3((x0 + x1) * 0.5f, h * 0.5f, z0), new Vector3(x1 - x0, h, th));
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3(x0, h * 0.5f, (z0 + z1) * 0.5f), new Vector3(th, h, z1 - z0));
                mk.Box(GreyboxMeshKit.MatTrim, new Vector3(x1, h * 0.5f, (z0 + z1) * 0.5f), new Vector3(th, h, z1 - z0));
            }
        }

        private static void BuildGable(GreyboxMeshKit mk, RectF q, float baseY)
        {
            float qW = q.W, qD = q.D; var qc = q.Center;
            bool ridgeX = qW >= qD;
            float span = ridgeX ? qD : qW, length = (ridgeX ? qW : qD) + 0.5f;
            float rise = span * 0.3f, half = span * 0.5f + 0.25f;
            float slope = Mathf.Sqrt(half * half + rise * rise);
            float ang = Mathf.Atan2(rise, half) * Mathf.Rad2Deg;
            var o = new Vector3(qc.x, 0f, qc.y);
            for (int side = -1; side <= 1; side += 2)
            {
                Quaternion rot; Vector3 c;
                // Each slope's outer (eave) edge is low and its inner edge meets the ridge.
                if (ridgeX) { rot = Quaternion.Euler(side * ang, 0f, 0f); c = new Vector3(0f, baseY + rise * 0.5f, side * half * 0.5f); }
                else { rot = Quaternion.Euler(0f, 0f, -side * ang); c = new Vector3(side * half * 0.5f, baseY + rise * 0.5f, 0f); }
                mk.Box(GreyboxMeshKit.MatRoof, c + o, ridgeX ? new Vector3(length, 0.15f, slope) : new Vector3(slope, 0.15f, length), rot);
            }
            // Gable ends.
            float e = (ridgeX ? qW : qD) * 0.5f;
            float s2 = span * 0.5f;
            for (int end = -1; end <= 1; end += 2)
            {
                if (ridgeX) mk.Triangle(GreyboxMeshKit.MatWall, o + new Vector3(end * e, baseY, -s2), o + new Vector3(end * e, baseY, s2), o + new Vector3(end * e, baseY + rise, 0f));
                else mk.Triangle(GreyboxMeshKit.MatWall, o + new Vector3(-s2, baseY, end * e), o + new Vector3(s2, baseY, end * e), o + new Vector3(0f, baseY + rise, end * e));
            }
        }

        private static void BuildLod(GameObject root, GeneratedBuilding gb, BuildingPlan p, BuildingKit kit, int layer)
        {
            var all = new List<Renderer>(root.GetComponentsInChildren<Renderer>(true));
            var shellKit = new GreyboxMeshKit();
            float h = p.floors * p.floorHeight + kit.slabThickness;
            foreach (var q in Parts(p))
                shellKit.Box(GreyboxMeshKit.MatWall, new Vector3(q.Center.x, h * 0.5f, q.Center.y), new Vector3(q.W, h, q.D), false);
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
