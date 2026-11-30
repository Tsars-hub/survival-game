using System.Collections.Generic;
using DeadAlive.Core;
using Unity.AI.Navigation;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace DeadAlive.World
{
    /// <summary>
    /// Instantiates settlement buildings when their tile streams in (identically on server and clients),
    /// assigns deterministic stable IDs to interactables and bakes a runtime NavMesh on the server.
    /// </summary>
    public class SettlementStamper : MonoBehaviour, ITileContentProvider
    {
        public class SpawnedSettlement
        {
            public SettlementData Data;
            public GameObject Root;
            public NavMeshSurface Surface;
            public bool NavMeshBaked;
            public bool NavDirty;
            public AsyncOperation BakeOp;
        }

        [Header("References")]
        [SerializeField] private WorldGenerator _generator;

        [Header("NavMesh")]
        [Tooltip("Extra meters around the settlement radius covered by the NavMesh.")]
        [SerializeField] private float _navMeshMargin = 120f;
        [SerializeField] private LayerMask _navMeshLayers = ~0;

        [Header("Building")]
        [Tooltip("Main-thread budget per frame for building lots (ms).")]
        [SerializeField] private float _buildBudgetMs = 4f;

        [Header("Activation (distance from a player to the settlement bounds)")]
        [SerializeField] private float _activationDistance = 650f;
        [SerializeField] private float _deactivationDistance = 850f;
        [SerializeField] private float _scanInterval = 0.5f;
        private float _nextScan;

        private readonly Dictionary<int, SpawnedSettlement> _spawned = new Dictionary<int, SpawnedSettlement>();
        private WorldStreamer _streamer;
        private BuildingFactory _factory;

        public BuildingFactory Factory => _factory;

        public IReadOnlyDictionary<int, SpawnedSettlement> Spawned => _spawned;
        public event System.Action<SpawnedSettlement> SettlementSpawned;
        public event System.Action<SpawnedSettlement> SettlementDespawned;
        public event System.Action<SpawnedSettlement> NavMeshReady;

        private void Awake() => Services.Register(this);

        private void OnDestroy() => Services.Unregister(this);

        private static bool IsServer => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;

        public void OnTileBuilt(Vector2Int tile)
        {
            if (_streamer == null) _streamer = Services.Get<WorldStreamer>();
            _nextScan = 0f; // re-evaluate activation soon
            // Terrain under an already baked settlement appeared: refresh its NavMesh.
            foreach (var sp in _spawned.Values)
                if (sp.NavMeshBaked && TileOverlaps(sp.Data, tile, _navMeshMargin)) sp.NavDirty = true;
        }

        private bool TileOverlaps(SettlementData s, Vector2Int tile, float margin)
        {
            var min = _generator.WorldToTile(new Vector3(s.boundsMin.x - margin, 0f, s.boundsMin.y - margin));
            var max = _generator.WorldToTile(new Vector3(s.boundsMax.x + margin, 0f, s.boundsMax.y + margin));
            return tile.x >= min.x && tile.x <= max.x && tile.y >= min.y && tile.y <= max.y;
        }

        public void OnTileUnloaded(Vector2Int tile) => _nextScan = 0f;

        /// <summary>
        /// Multi-tile activation: a settlement spawns when a focus (player) is within the activation distance of its
        /// bounds and at least one tile overlapping the bounds is built; it despawns beyond the deactivation distance
        /// or when none of its tiles are loaded.
        /// </summary>
        private void ScanActivation()
        {
            if (_generator == null || !_generator.IsInitialized || _streamer == null) return;
            var remove = new List<int>();
            foreach (var s in _generator.Settlements)
            {
                bool spawned = _spawned.ContainsKey(s.id);
                float d = DistanceToNearestFocus(s);
                bool tiles = AnyTileLoaded(s);
                if (!spawned && tiles && d <= _activationDistance) Spawn(s);
                else if (spawned && (!tiles || d > _deactivationDistance)) remove.Add(s.id);
            }
            foreach (var id in remove) Despawn(id);
        }

        private float DistanceToNearestFocus(SettlementData s)
        {
            var p = _streamer.NearestFocusPosition(s.center);
            return p.HasValue ? s.DistanceToBounds(p.Value) : float.MaxValue;
        }

        private bool AnyTileLoaded(SettlementData s)
        {
            var min = _generator.WorldToTile(new Vector3(s.boundsMin.x, 0f, s.boundsMin.y));
            var max = _generator.WorldToTile(new Vector3(s.boundsMax.x, 0f, s.boundsMax.y));
            for (int z = min.y; z <= max.y; z++)
                for (int x = min.x; x <= max.x; x++)
                    if (_streamer.IsTileLoaded(new Vector2Int(x, z))) return true;
            return false;
        }

        private void Despawn(int id)
        {
            if (!_spawned.TryGetValue(id, out var sp)) return;
            _factory?.Cancel(id);
            SettlementDespawned?.Invoke(sp);
            if (sp.Surface != null) sp.Surface.RemoveData();
            Destroy(sp.Root);
            _spawned.Remove(id);
        }

        private void Spawn(SettlementData s)
        {
            _factory ??= new BuildingFactory(_generator.Catalog, _generator.Buildings);
            var root = new GameObject($"Settlement_{s.id}_{s.name}");
            root.transform.SetParent(transform, false);
            root.transform.position = s.center;
            var sp = new SpawnedSettlement { Data = s, Root = root };

            var kit = _generator.Buildings != null ? _generator.Buildings.kit : null;
            if (kit != null && kit.materials != null && kit.materials.Length >= GreyboxMeshKit.SlotCount)
                SettlementSigns.Build(s, _generator, root.transform, kit.materials[GreyboxMeshKit.MatTrim], kit.materials[GreyboxMeshKit.MatGlass]);

            // Nearest lots to a player are built first (time-sliced in Update).
            var focus = _streamer != null ? _streamer.NearestFocusPosition(s.center) : null;
            for (int i = 0; i < s.lots.Count; i++)
            {
                float prio = focus.HasValue ? (s.lots[i].position - focus.Value).sqrMagnitude : i;
                _factory.Enqueue(s.id, i, prio);
            }

            _spawned.Add(s.id, sp);
            SettlementSpawned?.Invoke(sp);
        }

        /// <summary>True when every lot of the settlement has been built.</summary>
        public bool IsComplete(int settlementId) => _spawned.ContainsKey(settlementId) && (_factory == null || _factory.PendingFor(settlementId) == 0);

        private void TryBakePending()
        {
            if (!IsServer || _streamer == null) return;
            foreach (var sp in _spawned.Values)
            {
                if (sp.BakeOp != null) continue;
                if (sp.NavMeshBaked)
                {
                    if (sp.NavDirty && sp.Surface != null)
                    {
                        sp.NavDirty = false;
                        sp.BakeOp = sp.Surface.UpdateNavMesh(sp.Surface.navMeshData);
                        sp.BakeOp.completed += _ => sp.BakeOp = null;
                    }
                    continue;
                }
                if (!IsComplete(sp.Data.id)) continue;
                // Large cities may extend beyond the server's loaded tiles: bake what exists now, refresh as tiles stream in.
                if (!AnyTileLoaded(sp.Data)) continue;
                Bake(sp);
            }
        }

        private bool AreTilesLoadedOver(SettlementData s, float margin)
        {
            var min = _generator.WorldToTile(new Vector3(s.boundsMin.x - margin, 0f, s.boundsMin.y - margin));
            var max = _generator.WorldToTile(new Vector3(s.boundsMax.x + margin, 0f, s.boundsMax.y + margin));
            for (int z = min.y; z <= max.y; z++)
                for (int x = min.x; x <= max.x; x++)
                    if (!_streamer.IsTileLoaded(new Vector2Int(x, z))) return false;
            return true;
        }

        /// <summary>One NavMesh per settlement covering its bounds + margin (separate NavMeshData don't stitch, so no chunking).</summary>
        private void Bake(SpawnedSettlement sp)
        {
            var s = sp.Data;
            var surface = sp.Root.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.Volume;
            var boundsCenter = new Vector3((s.boundsMin.x + s.boundsMax.x) * 0.5f, s.center.y, (s.boundsMin.y + s.boundsMax.y) * 0.5f);
            surface.size = new Vector3(s.boundsMax.x - s.boundsMin.x + _navMeshMargin * 2f, 260f, s.boundsMax.y - s.boundsMin.y + _navMeshMargin * 2f);
            surface.center = sp.Root.transform.InverseTransformPoint(boundsCenter);
            surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            surface.layerMask = _navMeshLayers;
            surface.agentTypeID = 0;
            surface.navMeshData = new NavMeshData(surface.agentTypeID) { position = sp.Root.transform.position };
            surface.AddData();
            sp.Surface = surface;
            sp.BakeOp = surface.UpdateNavMesh(surface.navMeshData);
            sp.BakeOp.completed += _ =>
            {
                sp.NavMeshBaked = true;
                sp.BakeOp = null;
                Debug.Log($"[SettlementStamper] NavMesh ready for {sp.Data.name}.");
                NavMeshReady?.Invoke(sp);
            };
        }

        private void Update()
        {
            if (_streamer == null) _streamer = Services.Get<WorldStreamer>();
            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + _scanInterval;
                ScanActivation();
            }
            if (_factory != null && _factory.Pending > 0)
                _factory.Pump(_buildBudgetMs, id => _spawned.TryGetValue(id, out var sp) ? (sp.Data, sp.Root.transform) : (null, null));
            // Re-check periodically in case tiles or buildings finished after the settlement spawned.
            if (Time.frameCount % 30 == 0) TryBakePending();
        }
    }
}
