using System.Collections.Generic;
using DeadAlive.Core;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadAlive.World
{
    /// <summary>
    /// Builds asphalt ribbon meshes (Highway/Secondary/Street) and simple greybox beam bridges for each streamed
    /// tile. Dirt tracks are splat-only. Identical on every peer; ribbons carry MeshColliders for vehicles (M7).
    /// </summary>
    public class RoadMeshBuilder : MonoBehaviour, ITileContentProvider
    {
        [Header("References")]
        [SerializeField] private WorldGenerator _generator;
        [SerializeField] private WorldStreamer _streamer;

        [Header("Ribbon")]
        [Tooltip("Vertical skirt along the edges that hides gaps to the terrain.")]
        [SerializeField] private float _skirtDepth = 0.6f;
        [Tooltip("Per-class extra lift so overlapping ribbons at junctions don't z-fight (Highway, Secondary, Dirt, Street).")]
        [SerializeField] private Vector4 _classLift = new Vector4(0.03f, 0.02f, 0f, 0.01f);

        [Header("Bridges")]
        [SerializeField] private float _deckThickness = 0.8f;
        [SerializeField] private float _railHeight = 1.0f;
        [SerializeField] private float _pierSpacing = 18f;

        private class TileContent { public GameObject Root; public readonly List<Mesh> Meshes = new List<Mesh>(); }
        private readonly Dictionary<Vector2Int, TileContent> _tiles = new Dictionary<Vector2Int, TileContent>();
        private int _roadLayer;

        private void Awake()
        {
            _roadLayer = LayerMask.NameToLayer("Terrain");
            if (_roadLayer < 0) _roadLayer = 0;
        }

        private void Start()
        {
            if (_generator == null) _generator = Services.Get<WorldGenerator>();
            if (_streamer == null) _streamer = Services.Get<WorldStreamer>();
            if (_streamer != null) _streamer.RegisterProvider(this);
        }

        private void OnDestroy()
        {
            if (_streamer != null) _streamer.UnregisterProvider(this);
            foreach (var c in _tiles.Values) Release(c);
            _tiles.Clear();
        }

        public void OnTileBuilt(Vector2Int tile)
        {
            if (_generator == null || !_generator.IsInitialized || _tiles.ContainsKey(tile)) return;
            var layout = _generator.Layout;
            var rs = _generator.RoadSettings;
            if (layout == null || rs == null) return;
            float size = _generator.Settings.tileSize;
            Vector2 o = _generator.TileOrigin(tile.x, tile.y);
            var rect = new float4(o.x, o.y, o.x + size, o.y + size);

            var content = new TileContent { Root = new GameObject($"Roads_{tile.x}_{tile.y}") };
            content.Root.transform.SetParent(transform, false);
            content.Root.layer = _roadLayer;

            var verts = new List<Vector3>(4096); var uvs = new List<Vector2>(4096); var tris = new List<int>(8192);
            for (int ri = 0; ri < layout.roads.Count; ri++)
            {
                var r = layout.roads[ri];
                if (!rs.Spec(r.cls).mesh) continue;
                AddRibbon(layout, ri, r, rect, rs.meshLift + _classLift[(int)r.cls], verts, uvs, tris);
            }
            if (verts.Count > 0) AddMeshObject(content, "Asphalt", verts, uvs, tris, rs.asphaltMaterial, true);

            // Bridges are owned by the tile containing their midpoint.
            verts.Clear(); uvs.Clear(); tris.Clear();
            foreach (var c in layout.crossings)
            {
                if (c.kind != CrossingKind.Bridge) continue;
                var r = layout.roads[c.road];
                var mid = r.points[(c.startIdx + c.endIdx) / 2];
                if (mid.x < rect.x || mid.z < rect.y || mid.x >= rect.z || mid.z >= rect.w) continue;
                AddBridge(r, c, verts, uvs, tris);
            }
            if (verts.Count > 0) AddMeshObject(content, "Bridges", verts, uvs, tris, rs.bridgeMaterial, true);

            _tiles[tile] = content;
        }

        public void OnTileUnloaded(Vector2Int tile)
        {
            if (!_tiles.TryGetValue(tile, out var c)) return;
            Release(c);
            _tiles.Remove(tile);
        }

        private static void Release(TileContent c)
        {
            foreach (var m in c.Meshes) if (m != null) Destroy(m);
            if (c.Root != null) Destroy(c.Root);
        }

        private void AddMeshObject(TileContent content, string name, List<Vector3> verts, List<Vector2> uvs, List<int> tris, Material mat, bool collider)
        {
            var mesh = new Mesh { name = name, indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(verts); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            content.Meshes.Add(mesh);
            var go = new GameObject(name) { layer = _roadLayer };
            go.transform.SetParent(content.Root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            if (collider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        private static bool OnBridge(WorldLayout layout, int road, int segIndex)
        {
            foreach (var c in layout.crossings)
                if (c.road == road && c.kind == CrossingKind.Bridge && segIndex >= c.startIdx && segIndex < c.endIdx) return true;
            return false;
        }

        private void AddRibbon(WorldLayout layout, int ri, RoadPath r, float4 rect, float lift, List<Vector3> verts, List<Vector2> uvs, List<int> tris)
        {
            int n = r.points.Count;
            float half = r.width * 0.5f;
            float margin = half + 2f;
            float v = 0f;
            int prevBase = -1;
            for (int i = 0; i < n; i++)
            {
                var p = r.points[i];
                bool inTile = p.x >= rect.x - margin - 8f && p.z >= rect.y - margin - 8f && p.x <= rect.z + margin + 8f && p.z <= rect.w + margin + 8f;
                bool bridged = i > 0 && OnBridge(layout, ri, i - 1);
                if (!inTile) { prevBase = -1; continue; }
                float2 dir = i < n - 1 ? r.points[i + 1].xz - p.xz : p.xz - r.points[i - 1].xz;
                if (i > 0 && i < n - 1) dir = r.points[i + 1].xz - r.points[i - 1].xz; // averaged tangent at joints
                dir = math.normalizesafe(dir, new float2(1, 0));
                float2 nrm = new float2(-dir.y, dir.x);
                if (i > 0) v += math.distance(p.xz, r.points[i - 1].xz) / r.width;
                float y = p.y + lift;
                int b = verts.Count;
                verts.Add(new Vector3(p.x - nrm.x * half, y - _skirtDepth, p.z - nrm.y * half));
                verts.Add(new Vector3(p.x - nrm.x * half, y, p.z - nrm.y * half));
                verts.Add(new Vector3(p.x + nrm.x * half, y, p.z + nrm.y * half));
                verts.Add(new Vector3(p.x + nrm.x * half, y - _skirtDepth, p.z + nrm.y * half));
                uvs.Add(new Vector2(-0.05f, v)); uvs.Add(new Vector2(0f, v)); uvs.Add(new Vector2(1f, v)); uvs.Add(new Vector2(1.05f, v));
                if (prevBase >= 0 && !bridged)
                {
                    int a = prevBase;
                    // top
                    tris.Add(a + 1); tris.Add(b + 1); tris.Add(a + 2);
                    tris.Add(a + 2); tris.Add(b + 1); tris.Add(b + 2);
                    // left skirt
                    tris.Add(a); tris.Add(b); tris.Add(a + 1);
                    tris.Add(a + 1); tris.Add(b); tris.Add(b + 1);
                    // right skirt
                    tris.Add(a + 2); tris.Add(b + 2); tris.Add(a + 3);
                    tris.Add(a + 3); tris.Add(b + 2); tris.Add(b + 3);
                }
                prevBase = b;
            }
        }

        private void AddBridge(RoadPath r, RoadCrossing c, List<Vector3> verts, List<Vector2> uvs, List<int> tris)
        {
            float half = r.width * 0.5f + 0.5f;
            for (int i = c.startIdx; i < c.endIdx; i++)
            {
                var a = r.points[i]; var b = r.points[i + 1];
                float2 dir = math.normalizesafe(b.xz - a.xz, new float2(1, 0));
                float2 nrm = new float2(-dir.y, dir.x);
                float y = c.deckY + 0.1f;
                // Deck slab
                Quad(verts, uvs, tris, Pt(a, nrm, -half, y), Pt(b, nrm, -half, y), Pt(b, nrm, half, y), Pt(a, nrm, half, y));
                Quad(verts, uvs, tris, Pt(a, nrm, half, y - _deckThickness), Pt(b, nrm, half, y - _deckThickness), Pt(b, nrm, -half, y - _deckThickness), Pt(a, nrm, -half, y - _deckThickness));
                Quad(verts, uvs, tris, Pt(a, nrm, -half, y - _deckThickness), Pt(b, nrm, -half, y - _deckThickness), Pt(b, nrm, -half, y), Pt(a, nrm, -half, y));
                Quad(verts, uvs, tris, Pt(a, nrm, half, y), Pt(b, nrm, half, y), Pt(b, nrm, half, y - _deckThickness), Pt(a, nrm, half, y - _deckThickness));
                // Rails (thin walls both sides)
                for (int side = -1; side <= 1; side += 2)
                {
                    float o = side * (half - 0.15f), o2 = side * half;
                    Quad(verts, uvs, tris, Pt(a, nrm, o, y), Pt(b, nrm, o, y), Pt(b, nrm, o, y + _railHeight), Pt(a, nrm, o, y + _railHeight));
                    Quad(verts, uvs, tris, Pt(a, nrm, o2, y + _railHeight), Pt(b, nrm, o2, y + _railHeight), Pt(b, nrm, o2, y), Pt(a, nrm, o2, y));
                    Quad(verts, uvs, tris, Pt(a, nrm, o, y + _railHeight), Pt(b, nrm, o, y + _railHeight), Pt(b, nrm, o2, y + _railHeight), Pt(a, nrm, o2, y + _railHeight));
                }
            }
            // Piers: square columns down to the river bed.
            float length = 0f;
            for (int i = c.startIdx; i < c.endIdx; i++) length += math.distance(r.points[i].xz, r.points[i + 1].xz);
            int piers = Mathf.Max(1, Mathf.FloorToInt(length / _pierSpacing));
            for (int k = 1; k <= piers; k++)
            {
                float target = length * k / (piers + 1), acc = 0f;
                for (int i = c.startIdx; i < c.endIdx; i++)
                {
                    float seg = math.distance(r.points[i].xz, r.points[i + 1].xz);
                    if (acc + seg >= target)
                    {
                        var p = math.lerp(r.points[i], r.points[i + 1], (target - acc) / math.max(seg, 1e-3f));
                        float bottom = _generator.HeightAt(p.x, p.z) - 1.5f;
                        Box(verts, uvs, tris, new Vector3(p.x, (c.deckY - _deckThickness + bottom) * 0.5f, p.z), new Vector3(1.2f, c.deckY - _deckThickness - bottom, 1.2f));
                        break;
                    }
                    acc += seg;
                }
            }
        }

        private static Vector3 Pt(float3 p, float2 nrm, float offset, float y) => new Vector3(p.x + nrm.x * offset, y, p.z + nrm.y * offset);

        private static void Quad(List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(0, 1)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(1, 0));
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        private static void Box(List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 c, Vector3 s)
        {
            Vector3 h = s * 0.5f;
            Vector3 p000 = c + new Vector3(-h.x, -h.y, -h.z), p100 = c + new Vector3(h.x, -h.y, -h.z), p010 = c + new Vector3(-h.x, h.y, -h.z), p110 = c + new Vector3(h.x, h.y, -h.z);
            Vector3 p001 = c + new Vector3(-h.x, -h.y, h.z), p101 = c + new Vector3(h.x, -h.y, h.z), p011 = c + new Vector3(-h.x, h.y, h.z), p111 = c + new Vector3(h.x, h.y, h.z);
            Quad(v, uv, t, p000, p010, p110, p100); // -z
            Quad(v, uv, t, p101, p111, p011, p001); // +z
            Quad(v, uv, t, p001, p011, p010, p000); // -x
            Quad(v, uv, t, p100, p110, p111, p101); // +x
            Quad(v, uv, t, p010, p011, p111, p110); // top
        }
    }
}
