using System.Collections.Generic;
using DeadAlive.Core;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadAlive.World
{
    /// <summary>
    /// A12 undergrowth layer (bushes, saplings, ferns, deadfall, stumps, boulders). Deterministic per tile from seed +
    /// layout, rendered with GPU instancing in 64 m chunks (distance-culled per type). Logs, stumps and boulders get
    /// pooled BoxColliders only within <see cref="_colliderRadius"/> of a streaming focus. Nothing is stored; removals
    /// (M6 clearing) are kept as per-tile removal sets.
    /// </summary>
    public class VegetationScatterProvider : MonoBehaviour, ITileContentProvider
    {
        [Header("References")]
        [SerializeField] private WorldGenerator _generator;
        [SerializeField] private WorldStreamer _streamer;

        [Header("Rendering")]
        [Tooltip("Chunk edge (m) used for culling batches.")] [SerializeField] private float _chunkSize = 64f;
        [Tooltip("Global draw distance multiplier (quality setting hook).")] [SerializeField] private float _distanceScale = 1f;

        [Header("Colliders")]
        [SerializeField] private float _colliderRadius = 60f;
        [SerializeField] private float _colliderRefresh = 0.25f;

        private struct Batch { public int type; public Bounds bounds; public Matrix4x4[] matrices; public int count; }

        private class TileData
        {
            public JobHandle handle;
            public NativeList<ScatterOut> output;
            public NativeArray<float4> blocked, types;
            public bool ready;
            public ScatterOut[] instances = new ScatterOut[0];
            public readonly List<Batch> batches = new List<Batch>();
            public readonly List<int> colliderInstances = new List<int>();
            public readonly HashSet<int> removed = new HashSet<int>();
        }

        private readonly Dictionary<Vector2Int, TileData> _tiles = new Dictionary<Vector2Int, TileData>();
        private readonly Dictionary<long, BoxCollider> _activeColliders = new Dictionary<long, BoxCollider>();
        private readonly Stack<BoxCollider> _pool = new Stack<BoxCollider>();
        private readonly List<Vector3> _focus = new List<Vector3>();
        private readonly HashSet<long> _wanted = new HashSet<long>();
        private readonly List<long> _release = new List<long>();
        private RenderParams[] _renderParams;
        private bool _render;
        private float _nextColliderScan;
        private Camera _camera;
        private Transform _colliderRoot;
        private int _colliderLayer;

        public int InstanceCount { get { int n = 0; foreach (var t in _tiles.Values) n += t.instances.Length; return n; } }
        public int ActiveColliderCount => _activeColliders.Count;

        private void Awake()
        {
            _render = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
            _colliderRoot = new GameObject("UndergrowthColliders").transform;
            _colliderRoot.SetParent(transform, false);
            _colliderLayer = LayerMask.NameToLayer("Terrain");
            if (_colliderLayer < 0) _colliderLayer = 0;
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
            foreach (var t in _tiles.Values) DisposeJob(t);
            _tiles.Clear();
        }

        private UndergrowthEntry[] Entries => _generator != null && _generator.Settings != null ? _generator.Settings.undergrowth : null;

        #region Tile lifecycle
        public void OnTileBuilt(Vector2Int tile)
        {
            var entries = Entries;
            if (_generator == null || !_generator.IsInitialized || entries == null || entries.Length == 0 || !_generator.Forest.IsCreated) return;
            if (_tiles.ContainsKey(tile)) return;
            var s = _generator.Settings;
            Vector2 o = _generator.TileOrigin(tile.x, tile.y);
            var data = new TileData
            {
                output = new NativeList<ScatterOut>(2048, Allocator.Persistent),
                blocked = BlockedBoxes(o, s.tileSize),
                types = new NativeArray<float4>(entries.Length, Allocator.Persistent)
            };
            for (int i = 0; i < entries.Length; i++)
                data.types[i] = new float4(entries[i].weight, entries[i].forestBias, entries[i].scaleRange.x, Mathf.Max(entries[i].scaleRange.x, entries[i].scaleRange.y));
            var job = new UndergrowthJob
            {
                Params = _generator.Params, Layout = _generator.Native, Forest = _generator.Forest, Blocked = data.blocked, Types = data.types,
                TileSize = s.tileSize, OpenShare = s.undergrowthOpenShare, Origin = new float2(o.x, o.y),
                Seed = StableHash.Combine(_generator.Seed, tile.x * 31337 + 5, tile.y * 7177 + 3), Output = data.output
            };
            data.handle = job.Schedule();
            _tiles.Add(tile, data);
        }

        public void OnTileUnloaded(Vector2Int tile)
        {
            if (!_tiles.TryGetValue(tile, out var t)) return;
            DisposeJob(t);
            foreach (int idx in t.colliderInstances) ReleaseCollider(Key(tile, idx));
            _tiles.Remove(tile);
        }

        private NativeArray<float4> BlockedBoxes(Vector2 origin, float size)
        {
            var list = new List<float4>();
            foreach (var st in _generator.Settlements)
            {
                var b = new float4(st.boundsMin.x - 6f, st.boundsMin.y - 6f, st.boundsMax.x + 6f, st.boundsMax.y + 6f);
                if (b.z < origin.x || b.w < origin.y || b.x > origin.x + size || b.y > origin.y + size) continue;
                list.Add(b);
            }
            return new NativeArray<float4>(list.ToArray(), Allocator.Persistent);
        }

        private static void DisposeJob(TileData t)
        {
            if (t.output.IsCreated) { t.handle.Complete(); t.output.Dispose(); }
            if (t.blocked.IsCreated) t.blocked.Dispose();
            if (t.types.IsCreated) t.types.Dispose();
        }

        private void Finish(Vector2Int tile, TileData t)
        {
            t.handle.Complete();
            t.instances = t.output.AsArray().ToArray();
            DisposeJob(t);
            t.ready = true;
            RebuildBatches(tile, t);
        }

        private void RebuildBatches(Vector2Int tile, TileData t)
        {
            var entries = Entries;
            t.batches.Clear();
            t.colliderInstances.Clear();
            var groups = new Dictionary<long, List<int>>();
            for (int i = 0; i < t.instances.Length; i++)
            {
                if (t.removed.Contains(i)) continue;
                var inst = t.instances[i];
                if (inst.type < 0 || inst.type >= entries.Length) continue;
                if (entries[inst.type].collider) t.colliderInstances.Add(i);
                int cx = Mathf.FloorToInt(inst.position.x / _chunkSize), cz = Mathf.FloorToInt(inst.position.z / _chunkSize);
                long key = ((long)inst.type << 40) ^ ((long)(cx + 4096) << 20) ^ (long)(cz + 4096);
                if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<int>();
                list.Add(i);
            }
            foreach (var g in groups.Values)
            {
                for (int start = 0; start < g.Count; start += 1023)
                {
                    int count = Mathf.Min(1023, g.Count - start);
                    var mats = new Matrix4x4[count];
                    var first = t.instances[g[start]];
                    var bounds = new Bounds(first.position, Vector3.one);
                    for (int k = 0; k < count; k++)
                    {
                        mats[k] = Matrix(t.instances[g[start + k]]);
                        bounds.Encapsulate(t.instances[g[start + k]].position);
                    }
                    bounds.Expand(new Vector3(8f, 6f, 8f));
                    t.batches.Add(new Batch { type = first.type, bounds = bounds, matrices = mats, count = count });
                }
            }
        }

        private static Matrix4x4 Matrix(in ScatterOut s) =>
            Matrix4x4.TRS(s.position, Quaternion.Euler(0f, s.yaw, 0f), Vector3.one * s.scale);
        #endregion

        #region Update / render / colliders
        private void Update()
        {
            foreach (var kv in _tiles)
                if (!kv.Value.ready && kv.Value.handle.IsCompleted) { Finish(kv.Key, kv.Value); break; } // one tile per frame

            if (Time.unscaledTime >= _nextColliderScan)
            {
                _nextColliderScan = Time.unscaledTime + _colliderRefresh;
                RefreshColliders();
            }
            if (_render) Render();
        }

        private void Render()
        {
            var entries = Entries;
            if (entries == null) return;
            if (_camera == null || !_camera.isActiveAndEnabled) _camera = Camera.main;
            if (_camera == null) return;
            if (_renderParams == null || _renderParams.Length != entries.Length) BuildRenderParams(entries);
            Vector3 cam = _camera.transform.position;
            foreach (var t in _tiles.Values)
            {
                if (!t.ready) continue;
                foreach (var b in t.batches)
                {
                    var e = entries[b.type];
                    if (e.mesh == null || e.material == null) continue;
                    float maxD = e.drawDistance * _distanceScale;
                    if (b.bounds.SqrDistance(cam) > maxD * maxD) continue;
                    var rp = _renderParams[b.type];
                    rp.worldBounds = b.bounds;
                    Graphics.RenderMeshInstanced(rp, e.mesh, 0, b.matrices, b.count);
                }
            }
        }

        private void BuildRenderParams(UndergrowthEntry[] entries)
        {
            _renderParams = new RenderParams[entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                _renderParams[i] = new RenderParams(entries[i].material)
                {
                    shadowCastingMode = entries[i].forestBias > 0.8f && !entries[i].collider ? ShadowCastingMode.Off : ShadowCastingMode.On,
                    receiveShadows = true,
                    layer = gameObject.layer
                };
            }
        }

        private void RefreshColliders()
        {
            var entries = Entries;
            if (_streamer == null || entries == null) return;
            _streamer.GetFocusPositions(_focus);
            _wanted.Clear();
            float r2 = _colliderRadius * _colliderRadius;
            float tile = _generator.Settings.tileSize;
            foreach (var kv in _tiles)
            {
                var t = kv.Value;
                if (!t.ready || t.colliderInstances.Count == 0) continue;
                Vector2 o = _generator.TileOrigin(kv.Key.x, kv.Key.y);
                bool near = false;
                foreach (var f in _focus)
                {
                    float dx = Mathf.Max(o.x - f.x, 0f, f.x - (o.x + tile)), dz = Mathf.Max(o.y - f.z, 0f, f.z - (o.y + tile));
                    if (dx * dx + dz * dz <= r2) { near = true; break; }
                }
                if (!near) continue;
                foreach (int idx in t.colliderInstances)
                {
                    var p = t.instances[idx].position;
                    foreach (var f in _focus)
                    {
                        float dx = p.x - f.x, dz = p.z - f.z;
                        if (dx * dx + dz * dz > r2) continue;
                        long key = Key(kv.Key, idx);
                        _wanted.Add(key);
                        if (!_activeColliders.ContainsKey(key)) AssignCollider(key, t.instances[idx], entries[t.instances[idx].type]);
                        break;
                    }
                }
            }
            _release.Clear();
            foreach (var key in _activeColliders.Keys) if (!_wanted.Contains(key)) _release.Add(key);
            foreach (var key in _release) ReleaseCollider(key);
        }

        private void AssignCollider(long key, in ScatterOut inst, in UndergrowthEntry e)
        {
            BoxCollider c;
            if (_pool.Count > 0) { c = _pool.Pop(); c.gameObject.SetActive(true); }
            else
            {
                var go = new GameObject("UG_Collider") { layer = _colliderLayer };
                go.transform.SetParent(_colliderRoot, false);
                c = go.AddComponent<BoxCollider>();
            }
            c.transform.SetPositionAndRotation(inst.position, Quaternion.Euler(0f, inst.yaw, 0f));
            c.transform.localScale = Vector3.one * inst.scale;
            c.size = e.colliderSize;
            c.center = e.colliderCenter;
            _activeColliders[key] = c;
        }

        private void ReleaseCollider(long key)
        {
            if (!_activeColliders.TryGetValue(key, out var c)) return;
            _activeColliders.Remove(key);
            if (c == null) return;
            c.gameObject.SetActive(false);
            _pool.Push(c);
        }

        private static long Key(Vector2Int tile, int idx) => ((long)(tile.x * 64 + tile.y) << 32) | (uint)idx;
        #endregion

        #region Queries & hooks
        /// <summary>
        /// Number of soft undergrowth pieces (no collider: bushes, ferns, saplings) within <paramref name="radius"/>.
        /// Hook for M3/M4 movement slow-down and rustle noise.
        /// </summary>
        public int CountSoftUndergrowth(Vector3 p, float radius)
        {
            var entries = Entries;
            if (_generator == null || entries == null) return 0;
            var tile = _generator.WorldToTile(p);
            if (!_tiles.TryGetValue(tile, out var t) || !t.ready) return 0;
            float r2 = radius * radius; int n = 0;
            for (int i = 0; i < t.instances.Length; i++)
            {
                var inst = t.instances[i];
                if (entries[inst.type].collider || t.removed.Contains(i)) continue;
                float dx = inst.position.x - p.x, dz = inst.position.z - p.z;
                if (dx * dx + dz * dz <= r2) n++;
            }
            return n;
        }

        /// <summary>M6 hook: clears one undergrowth instance (e.g. when building). Returns false if unknown.</summary>
        public bool RemoveInstance(Vector2Int tile, int index)
        {
            if (!_tiles.TryGetValue(tile, out var t) || !t.ready || index < 0 || index >= t.instances.Length) return false;
            if (!t.removed.Add(index)) return false;
            ReleaseCollider(Key(tile, index));
            RebuildBatches(tile, t);
            return true;
        }
        #endregion
    }
}
