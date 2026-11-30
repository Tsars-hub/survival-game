using System.Collections.Generic;
using DeadAlive.Core;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Loads/unloads terrain tiles (and settlements) around registered focus points.
    /// Clients register their local player (large radius); the server registers every player (collider radius).
    /// </summary>
    public class WorldStreamer : MonoBehaviour
    {
        private struct Focus { public Transform Transform; public bool IsLocal; }

        [Header("References")]
        [SerializeField] private WorldGenerator _generator;
        [SerializeField] private SettlementStamper _stamper;

        [Header("Budget")]
        [Tooltip("Maximum tiles generating in parallel (jobs).")]
        [SerializeField] private int _maxConcurrentJobs = 3;
        [Tooltip("Maximum tiles built on the main thread per frame.")]
        [SerializeField] private int _maxBuildsPerFrame = 1;

        private readonly Dictionary<Vector2Int, TerrainTile> _tiles = new Dictionary<Vector2Int, TerrainTile>();
        private readonly List<ITileContentProvider> _providers = new List<ITileContentProvider>();
        private readonly List<Focus> _focus = new List<Focus>();
        private readonly List<Vector2Int> _wanted = new List<Vector2Int>();
        private readonly HashSet<Vector2Int> _keep = new HashSet<Vector2Int>();
        private readonly List<Vector2Int> _toRemove = new List<Vector2Int>();
        private Transform _tileRoot;
        private int _terrainLayer;
        private float _nextScan;

        public event System.Action<Vector2Int> TileBuilt;
        public event System.Action<Vector2Int> TileUnloading;
        public int LoadedTileCount { get; private set; }

        private void Awake()
        {
            Services.Register(this);
            _tileRoot = new GameObject("TerrainTiles").transform;
            _tileRoot.SetParent(transform, false);
            _terrainLayer = LayerMask.NameToLayer("Terrain");
            if (_terrainLayer < 0) _terrainLayer = 0;
            if (_stamper != null) RegisterProvider(_stamper);
        }

        private void OnDestroy()
        {
            Services.Unregister(this);
            foreach (var t in _tiles.Values) t.Destroy();
            _tiles.Clear();
        }

        public void RegisterFocus(Transform t, bool isLocal)
        {
            if (t == null) return;
            UnregisterFocus(t);
            _focus.Add(new Focus { Transform = t, IsLocal = isLocal });
            _nextScan = 0f;
        }

        public void UnregisterFocus(Transform t) => _focus.RemoveAll(f => f.Transform == t || f.Transform == null);

        /// <summary>Registers per-tile content (water, roads, settlements). Already built tiles are replayed.</summary>
        public void RegisterProvider(ITileContentProvider provider)
        {
            if (provider == null || _providers.Contains(provider)) return;
            _providers.Add(provider);
            foreach (var t in _tiles.Values) if (t.State == TerrainTile.TileState.Built) provider.OnTileBuilt(t.Coord);
        }

        public void UnregisterProvider(ITileContentProvider provider) => _providers.Remove(provider);

        /// <summary>Distance (XZ) from p to the nearest registered focus, or float.MaxValue if none.</summary>
        public float NearestFocusDistance(Vector3 p)
        {
            float best = float.MaxValue;
            foreach (var f in _focus)
            {
                if (f.Transform == null) continue;
                var d = f.Transform.position - p; d.y = 0f;
                best = Mathf.Min(best, d.magnitude);
            }
            return best;
        }

        /// <summary>Fills <paramref name="into"/> with the positions of all registered focus points.</summary>
        public void GetFocusPositions(List<Vector3> into)
        {
            into.Clear();
            foreach (var f in _focus) if (f.Transform != null) into.Add(f.Transform.position);
        }

        public Vector3? NearestFocusPosition(Vector3 p)
        {
            float best = float.MaxValue; Vector3? pos = null;
            foreach (var f in _focus)
            {
                if (f.Transform == null) continue;
                float d = (f.Transform.position - p).sqrMagnitude;
                if (d < best) { best = d; pos = f.Transform.position; }
            }
            return pos;
        }

        /// <summary>True when the tile under the position has a built terrain collider.</summary>
        public bool IsReadyAt(Vector3 p)
        {
            if (_generator == null || !_generator.IsInitialized) return false;
            return _tiles.TryGetValue(_generator.WorldToTile(p), out var t) && t.State == TerrainTile.TileState.Built;
        }

        public bool IsTileLoaded(Vector2Int c) => _tiles.TryGetValue(c, out var t) && t.State == TerrainTile.TileState.Built;

        private void Update()
        {
            if (_generator == null || !_generator.IsInitialized) return;
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 0.5f;
                Scan();
            }
            Pump();
        }

        private void Scan()
        {
            var s = _generator.Settings;
            _wanted.Clear();
            _keep.Clear();
            int n = _generator.TilesPerSide;
            var dist = new Dictionary<Vector2Int, float>();

            foreach (var f in _focus)
            {
                if (f.Transform == null) continue;
                float load = f.IsLocal ? s.clientLoadRadius : s.serverLoadRadius;
                float unload = f.IsLocal ? s.clientUnloadRadius : s.serverUnloadRadius;
                Vector3 p = f.Transform.position;
                int r = Mathf.CeilToInt(unload / s.tileSize) + 1;
                Vector2Int center = _generator.WorldToTile(p);
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        var c = new Vector2Int(center.x + dx, center.y + dz);
                        if (c.x < 0 || c.y < 0 || c.x >= n || c.y >= n) continue;
                        float d = DistanceToTile(p, c);
                        if (d <= unload) _keep.Add(c);
                        if (d <= load)
                        {
                            if (!dist.TryGetValue(c, out var old) || d < old) dist[c] = d;
                        }
                    }
            }

            foreach (var kv in dist) if (!_tiles.ContainsKey(kv.Key)) _wanted.Add(kv.Key);
            _wanted.Sort((a, b) => dist[a].CompareTo(dist[b]));

            _toRemove.Clear();
            foreach (var kv in _tiles) if (!_keep.Contains(kv.Key)) _toRemove.Add(kv.Key);
            foreach (var c in _toRemove)
            {
                TileUnloading?.Invoke(c);
                foreach (var p in _providers) p.OnTileUnloaded(c);
                _tiles[c].Destroy();
                _tiles.Remove(c);
            }
            if (_toRemove.Count > 0) RefreshNeighbors();
        }

        private void Pump()
        {
            int scheduled = 0;
            foreach (var t in _tiles.Values) if (t.State == TerrainTile.TileState.Scheduled) scheduled++;
            while (scheduled < _maxConcurrentJobs && _wanted.Count > 0)
            {
                var c = _wanted[0];
                _wanted.RemoveAt(0);
                if (_tiles.ContainsKey(c)) continue;
                var tile = new TerrainTile(_generator, c);
                tile.Schedule();
                _tiles.Add(c, tile);
                scheduled++;
            }

            int builds = 0;
            Vector2Int? built = null;
            foreach (var t in _tiles.Values)
            {
                if (builds >= _maxBuildsPerFrame) break;
                if (t.State != TerrainTile.TileState.Scheduled || !t.IsJobComplete) continue;
                t.Build(_tileRoot, _terrainLayer);
                built = t.Coord;
                builds++;
            }
            if (built.HasValue)
            {
                RefreshNeighbors();
                LoadedTileCount = CountBuilt();
                foreach (var p in _providers) p.OnTileBuilt(built.Value);
                TileBuilt?.Invoke(built.Value);
            }
        }

        private int CountBuilt()
        {
            int c = 0;
            foreach (var t in _tiles.Values) if (t.State == TerrainTile.TileState.Built) c++;
            return c;
        }

        private float DistanceToTile(Vector3 p, Vector2Int c)
        {
            var o = _generator.TileOrigin(c.x, c.y);
            float size = _generator.Settings.tileSize;
            float dx = Mathf.Max(o.x - p.x, 0f, p.x - (o.x + size));
            float dz = Mathf.Max(o.y - p.z, 0f, p.z - (o.y + size));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private Terrain GetTerrain(int x, int z) =>
            _tiles.TryGetValue(new Vector2Int(x, z), out var t) && t.State == TerrainTile.TileState.Built ? t.Terrain : null;

        private void RefreshNeighbors()
        {
            foreach (var t in _tiles.Values)
            {
                if (t.State != TerrainTile.TileState.Built || t.Terrain == null) continue;
                var c = t.Coord;
                t.Terrain.SetNeighbors(GetTerrain(c.x - 1, c.y), GetTerrain(c.x, c.y + 1), GetTerrain(c.x + 1, c.y), GetTerrain(c.x, c.y - 1));
            }
        }
    }
}
