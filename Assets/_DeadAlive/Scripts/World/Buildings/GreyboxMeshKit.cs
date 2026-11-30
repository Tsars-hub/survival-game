using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadAlive.World
{
    public enum OpeningKind : byte { Door, Window, Gap }

    /// <summary>Opening in a wall, measured along the wall from its start point.</summary>
    public struct WallOpening
    {
        public float offset, width, height, sill;
        public OpeningKind kind;
    }

    /// <summary>
    /// Accumulates greybox geometry for one building in local space and produces one mesh per material slot plus
    /// axis-aligned box colliders (rotated boxes get their own child). Runtime port of the editor PrefabSetup.Builder.
    /// </summary>
    public sealed class GreyboxMeshKit
    {
        public const int MatWall = 0, MatFloor = 1, MatRoof = 2, MatTrim = 3, MatGlass = 4, MatFurniture = 5, MatMetal = 6, SlotCount = 7;

        private class Batch
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector3> N = new List<Vector3>();
            public readonly List<Vector2> UV = new List<Vector2>();
            public readonly List<int> T = new List<int>();
        }

        public struct ColliderBox { public Vector3 center, size; public Quaternion rotation; }

        private readonly Batch[] _batches = new Batch[SlotCount];
        public readonly List<ColliderBox> Colliders = new List<ColliderBox>();
        public int VertexCount { get { int c = 0; foreach (var b in _batches) if (b != null) c += b.V.Count; return c; } }

        private Batch B(int slot) => _batches[slot] ??= new Batch();
        public bool HasSlot(int slot) => _batches[slot] != null && _batches[slot].V.Count > 0;

        #region Primitives
        public void Box(int slot, Vector3 center, Vector3 size, bool collider = true) => Box(slot, center, size, Quaternion.identity, collider);

        public void Box(int slot, Vector3 center, Vector3 size, Quaternion rot, bool collider = true)
        {
            if (size.x <= 0.001f || size.y <= 0.001f || size.z <= 0.001f) return;
            var b = B(slot);
            Vector3 h = size * 0.5f;
            void Face(Vector3 n, Vector3 u, Vector3 v, float du, float dv)
            {
                int i = b.V.Count;
                Vector3 c = center + rot * Vector3.Scale(n, h);
                Vector3 ru = rot * u, rv = rot * v;
                b.V.Add(c - ru - rv); b.V.Add(c - ru + rv); b.V.Add(c + ru + rv); b.V.Add(c + ru - rv);
                Vector3 rn = rot * n;
                for (int k = 0; k < 4; k++) b.N.Add(rn);
                b.UV.Add(new Vector2(0, 0)); b.UV.Add(new Vector2(0, dv)); b.UV.Add(new Vector2(du, dv)); b.UV.Add(new Vector2(du, 0));
                b.T.Add(i); b.T.Add(i + 1); b.T.Add(i + 2); b.T.Add(i); b.T.Add(i + 2); b.T.Add(i + 3);
            }
            Face(Vector3.forward, new Vector3(-h.x, 0, 0), new Vector3(0, h.y, 0), size.x, size.y);
            Face(Vector3.back, new Vector3(h.x, 0, 0), new Vector3(0, h.y, 0), size.x, size.y);
            Face(Vector3.right, new Vector3(0, 0, h.z), new Vector3(0, h.y, 0), size.z, size.y);
            Face(Vector3.left, new Vector3(0, 0, -h.z), new Vector3(0, h.y, 0), size.z, size.y);
            Face(Vector3.up, new Vector3(h.x, 0, 0), new Vector3(0, 0, h.z), size.x, size.z);
            Face(Vector3.down, new Vector3(-h.x, 0, 0), new Vector3(0, 0, h.z), size.x, size.z);
            if (collider) Colliders.Add(new ColliderBox { center = center, size = size, rotation = rot });
        }

        /// <summary>Double-sided triangle (gable ends). No collider.</summary>
        public void Triangle(int slot, Vector3 a, Vector3 b, Vector3 c)
        {
            var bt = B(slot);
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            for (int side = 0; side < 2; side++)
            {
                int i = bt.V.Count;
                Vector3 nn = side == 0 ? n : -n;
                bt.V.Add(a); bt.V.Add(b); bt.V.Add(c);
                bt.N.Add(nn); bt.N.Add(nn); bt.N.Add(nn);
                bt.UV.Add(new Vector2(a.x, a.y)); bt.UV.Add(new Vector2(b.x, b.y)); bt.UV.Add(new Vector2(c.x, c.y));
                if (side == 0) { bt.T.Add(i); bt.T.Add(i + 1); bt.T.Add(i + 2); }
                else { bt.T.Add(i); bt.T.Add(i + 2); bt.T.Add(i + 1); }
            }
        }

        /// <summary>
        /// Wall from a to b (local XZ) starting at floor height y0. Openings are cut out; windows get a glass pane.
        /// Returns the wall yaw (degrees, Unity convention: forward along the wall).
        /// </summary>
        public float Wall(int slot, Vector2 a, Vector2 b, float y0, float height, float thickness, IList<WallOpening> openings, bool glass = true)
        {
            Vector2 dir = b - a;
            float len = dir.magnitude;
            if (len < 0.01f) return 0f;
            dir /= len;
            float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
            var rot = Quaternion.Euler(0, yaw, 0);
            bool axisAligned = Mathf.Abs(dir.x) < 1e-4f || Mathf.Abs(dir.y) < 1e-4f;

            void Segment(float from, float to, float bottom, float top, int matSlot, float thick, bool col)
            {
                if (to - from < 0.01f || top - bottom < 0.01f) return;
                Vector2 mid = a + dir * ((from + to) * 0.5f);
                var center = new Vector3(mid.x, y0 + (bottom + top) * 0.5f, mid.y);
                if (axisAligned)
                {
                    // Express as an axis-aligned box so the collider can live on the shared collider object.
                    bool alongZ = Mathf.Abs(dir.x) < 1e-4f;
                    var size = alongZ ? new Vector3(thick, top - bottom, to - from) : new Vector3(to - from, top - bottom, thick);
                    Box(matSlot, center, size, Quaternion.identity, col);
                }
                else Box(matSlot, center, new Vector3(thick, top - bottom, to - from), rot, col);
            }

            var list = new List<WallOpening>();
            if (openings != null) list.AddRange(openings);
            list.Sort((o1, o2) => o1.offset.CompareTo(o2.offset));
            float cursor = 0f;
            foreach (var o in list)
            {
                float s = Mathf.Clamp(o.offset - o.width * 0.5f, cursor, len), e = Mathf.Clamp(o.offset + o.width * 0.5f, s, len);
                Segment(cursor, s, 0f, height, slot, thickness, true);
                Segment(s, e, Mathf.Min(height, o.sill + o.height), height, slot, thickness, true); // lintel
                if (o.sill > 0f) Segment(s, e, 0f, o.sill, slot, thickness, true);                 // sill
                if (o.kind == OpeningKind.Window && glass) Segment(s, e, o.sill, o.sill + o.height, MatGlass, 0.04f, true);
                cursor = e;
            }
            Segment(cursor, len, 0f, height, slot, thickness, true);
            return yaw;
        }
        #endregion

        #region Output
        public Mesh BuildMesh(int slot, string name)
        {
            var b = _batches[slot];
            if (b == null || b.V.Count == 0) return null;
            var m = new Mesh { name = name, indexFormat = b.V.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(b.V); m.SetNormals(b.N); m.SetUVs(0, b.UV); m.SetTriangles(b.T, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Creates renderers (one per used material slot) and colliders under <paramref name="parent"/>.</summary>
        public List<Renderer> Emit(Transform parent, Material[] materials, int layer, out List<Mesh> meshes)
        {
            var renderers = new List<Renderer>();
            meshes = new List<Mesh>();
            for (int s = 0; s < SlotCount; s++)
            {
                var mesh = BuildMesh(s, $"Greybox_{s}");
                if (mesh == null) continue;
                meshes.Add(mesh);
                var go = new GameObject($"Mesh_{s}") { layer = layer };
                go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = materials != null && s < materials.Length ? materials[s] : null;
                renderers.Add(mr);
            }
            var colRoot = new GameObject("Colliders") { layer = layer };
            colRoot.transform.SetParent(parent, false);
            foreach (var c in Colliders)
            {
                if (c.rotation == Quaternion.identity)
                {
                    var bc = colRoot.AddComponent<BoxCollider>();
                    bc.center = c.center; bc.size = c.size;
                }
                else
                {
                    var child = new GameObject("RotCol") { layer = layer };
                    child.transform.SetParent(colRoot.transform, false);
                    child.transform.localPosition = c.center;
                    child.transform.localRotation = c.rotation;
                    child.AddComponent<BoxCollider>().size = c.size;
                }
            }
            return renderers;
        }
        #endregion
    }
}
