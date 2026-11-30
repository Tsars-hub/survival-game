using System.Collections.Generic;
using DeadAlive.Core;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadAlive.World
{
    /// <summary>Builds river ribbons and lake surfaces for each streamed tile (identical on every peer, no colliders).</summary>
    public class WaterMeshBuilder : MonoBehaviour, ITileContentProvider
    {
        [Header("References")]
        [SerializeField] private WorldGenerator _generator;
        [SerializeField] private WorldStreamer _streamer;

        [Header("Shape")]
        [Tooltip("Extra ribbon width on each side so the water surface tucks under the banks.")]
        [SerializeField] private float _riverOverlap = 1.5f;
        [Tooltip("Grid spacing of lake surface quads (m).")]
        [SerializeField] private float _lakeCell = 8f;
        [Tooltip("Lake polygon dilation (m) so shorelines are covered.")]
        [SerializeField] private float _lakeDilation = 12f;

        private readonly Dictionary<Vector2Int, GameObject> _tiles = new Dictionary<Vector2Int, GameObject>();
        private int _waterLayer;

        private void Awake()
        {
            _waterLayer = LayerMask.NameToLayer("Water");
            if (_waterLayer < 0) _waterLayer = 0;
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
            foreach (var go in _tiles.Values) DestroyTile(go);
            _tiles.Clear();
        }

        public void OnTileBuilt(Vector2Int tile)
        {
            if (_generator == null || !_generator.IsInitialized || _tiles.ContainsKey(tile)) return;
            var layout = _generator.Layout;
            if (layout == null) return;
            float size = _generator.Settings.tileSize;
            Vector2 o = _generator.TileOrigin(tile.x, tile.y);
            var rect = new float4(o.x, o.y, o.x + size, o.y + size);

            var verts = new List<Vector3>(1024);
            var uvs = new List<Vector2>(1024);
            var tris = new List<int>(2048);
            foreach (var r in layout.rivers) AddRiver(r, rect, verts, uvs, tris);
            foreach (var l in layout.lakes) AddLake(l, rect, verts, uvs, tris);
            if (verts.Count == 0) { _tiles[tile] = null; return; }

            var mesh = new Mesh { name = $"Water_{tile.x}_{tile.y}", indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject(mesh.name) { layer = _waterLayer };
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _generator.Settings.waterMaterial;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _tiles[tile] = go;
        }

        public void OnTileUnloaded(Vector2Int tile)
        {
            if (!_tiles.TryGetValue(tile, out var go)) return;
            DestroyTile(go);
            _tiles.Remove(tile);
        }

        private static void DestroyTile(GameObject go)
        {
            if (go == null) return;
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) Destroy(mf.sharedMesh);
            Destroy(go);
        }

        private void AddRiver(RiverPath r, float4 rect, List<Vector3> verts, List<Vector2> uvs, List<int> tris)
        {
            int n = r.points.Count;
            if (n < 2) return;
            int stripStart = -1;
            float v = 0f;
            for (int i = 0; i < n; i++)
            {
                float2 p = r.points[i];
                float half = r.width[i] * 0.5f + _riverOverlap;
                bool inside = p.x >= rect.x - half - 8f && p.y >= rect.y - half - 8f && p.x <= rect.z + half + 8f && p.y <= rect.w + half + 8f;
                if (!inside) { stripStart = -1; continue; }

                float2 dir = i < n - 1 ? r.points[i + 1] - p : p - r.points[i - 1];
                dir = math.normalizesafe(dir, new float2(1, 0));
                float2 nrm = new float2(-dir.y, dir.x);
                float y = r.surfaceY[i];
                if (i > 0) v += math.distance(p, r.points[i - 1]) / math.max(1f, r.width[i]);
                int vi = verts.Count;
                verts.Add(new Vector3(p.x - nrm.x * half, y, p.y - nrm.y * half));
                verts.Add(new Vector3(p.x + nrm.x * half, y, p.y + nrm.y * half));
                uvs.Add(new Vector2(0f, v)); uvs.Add(new Vector2(1f, v));
                if (stripStart >= 0)
                {
                    tris.Add(vi - 2); tris.Add(vi); tris.Add(vi - 1);
                    tris.Add(vi - 1); tris.Add(vi); tris.Add(vi + 1);
                }
                stripStart = vi;
            }
        }

        private void AddLake(LakeData l, float4 rect, List<Vector3> verts, List<Vector2> uvs, List<int> tris)
        {
            if (l.outline.Count < 3) return;
            float2 mn = new float2(float.MaxValue), mx = new float2(float.MinValue);
            foreach (var p in l.outline) { mn = math.min(mn, p); mx = math.max(mx, p); }
            mn -= _lakeDilation; mx += _lakeDilation;
            float x0 = math.max(mn.x, rect.x), z0 = math.max(mn.y, rect.y), x1 = math.min(mx.x, rect.z), z1 = math.min(mx.y, rect.w);
            if (x0 >= x1 || z0 >= z1) return;
            // Snap to the global lake grid so neighbouring tiles line up.
            x0 = math.floor(x0 / _lakeCell) * _lakeCell; z0 = math.floor(z0 / _lakeCell) * _lakeCell;
            float y = l.surfaceY;
            for (float z = z0; z < z1; z += _lakeCell)
                for (float x = x0; x < x1; x += _lakeCell)
                {
                    float2 c = new float2(x + _lakeCell * 0.5f, z + _lakeCell * 0.5f);
                    if (c.x < rect.x || c.y < rect.y || c.x >= rect.z || c.y >= rect.w) continue; // each quad belongs to one tile
                    if (!InsideDilated(l.outline, c)) continue;
                    int vi = verts.Count;
                    verts.Add(new Vector3(x, y, z)); verts.Add(new Vector3(x, y, z + _lakeCell));
                    verts.Add(new Vector3(x + _lakeCell, y, z + _lakeCell)); verts.Add(new Vector3(x + _lakeCell, y, z));
                    uvs.Add(new Vector2(x, z) * 0.05f); uvs.Add(new Vector2(x, z + _lakeCell) * 0.05f);
                    uvs.Add(new Vector2(x + _lakeCell, z + _lakeCell) * 0.05f); uvs.Add(new Vector2(x + _lakeCell, z) * 0.05f);
                    tris.Add(vi); tris.Add(vi + 1); tris.Add(vi + 2);
                    tris.Add(vi); tris.Add(vi + 2); tris.Add(vi + 3);
                }
        }

        private bool InsideDilated(List<float2> poly, float2 p)
        {
            if (Inside(poly, p)) return true;
            float d2 = _lakeDilation * _lakeDilation;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                float d = TerrainComposer.DistanceToSegment(p, poly[j], poly[i], out _);
                if (d * d <= d2) return true;
            }
            return false;
        }

        private static bool Inside(List<float2> poly, float2 p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                float2 a = poly[i], b = poly[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y + 1e-9f) + a.x) inside = !inside;
            }
            return inside;
        }
    }
}
