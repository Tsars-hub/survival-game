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
            public AsyncOperation BakeOp;
        }

        [Header("References")]
        [SerializeField] private WorldGenerator _generator;

        [Header("NavMesh")]
        [Tooltip("Extra meters around the settlement radius covered by the NavMesh.")]
        [SerializeField] private float _navMeshMargin = 120f;
        [SerializeField] private LayerMask _navMeshLayers = ~0;

        private readonly Dictionary<int, SpawnedSettlement> _spawned = new Dictionary<int, SpawnedSettlement>();
        private WorldStreamer _streamer;
        private int _buildingLayer;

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
            foreach (var s in _generator.Settlements)
            {
                if (!_spawned.ContainsKey(s.id) && _generator.WorldToTile(s.center) == tile) Spawn(s);
            }
            TryBakePending();
        }

        public void OnTileUnloaded(Vector2Int tile)
        {
            var remove = new List<int>();
            foreach (var kv in _spawned)
                if (_generator.WorldToTile(kv.Value.Data.center) == tile) remove.Add(kv.Key);
            foreach (var id in remove)
            {
                var sp = _spawned[id];
                SettlementDespawned?.Invoke(sp);
                if (sp.Surface != null) sp.Surface.RemoveData();
                Destroy(sp.Root);
                _spawned.Remove(id);
            }
        }

        private void Spawn(SettlementData s)
        {
            var root = new GameObject($"Settlement_{s.id}_{s.name}");
            root.transform.SetParent(transform, false);
            root.transform.position = s.center;
            var sp = new SpawnedSettlement { Data = s, Root = root };

            for (int i = 0; i < s.lots.Count; i++)
            {
                var lot = s.lots[i];
                var entry = _generator.Catalog != null ? _generator.Catalog.Get(lot.buildingId) : null;
                if (entry == null || entry.prefab == null) { Debug.LogWarning($"[SettlementStamper] Missing building '{lot.buildingId}'."); continue; }
                var b = Instantiate(entry.prefab, lot.position, Quaternion.Euler(0, lot.yaw, 0), root.transform);
                b.name = $"{lot.buildingId}_{i}";
                AssignStableIds(b, s.id, i);
            }

            _spawned.Add(s.id, sp);
            SettlementSpawned?.Invoke(sp);
        }

        /// <summary>IDs = hash(settlement, lot, component order). Identical on all peers because prefabs are identical.</summary>
        private static void AssignStableIds(GameObject building, int settlementId, int lotIndex)
        {
            var ids = building.GetComponentsInChildren<IStableIdentity>(true);
            for (int k = 0; k < ids.Length; k++)
            {
                uint id = StableHash.Combine(settlementId + 1, lotIndex + 1, k + 1);
                if (id == 0) id = 1;
                ids[k].SetStableId(id);
            }
        }

        private void TryBakePending()
        {
            if (!IsServer || _streamer == null) return;
            foreach (var sp in _spawned.Values)
            {
                if (sp.NavMeshBaked || sp.BakeOp != null) continue;
                if (!AreTilesLoadedAround(sp.Data.center, sp.Data.radius + _navMeshMargin)) continue;
                Bake(sp);
            }
        }

        private bool AreTilesLoadedAround(Vector3 c, float r)
        {
            var min = _generator.WorldToTile(c - new Vector3(r, 0, r));
            var max = _generator.WorldToTile(c + new Vector3(r, 0, r));
            for (int z = min.y; z <= max.y; z++)
                for (int x = min.x; x <= max.x; x++)
                    if (!_streamer.IsTileLoaded(new Vector2Int(x, z))) return false;
            return true;
        }

        private void Bake(SpawnedSettlement sp)
        {
            var surface = sp.Root.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.Volume;
            float size = (sp.Data.radius + _navMeshMargin) * 2f;
            surface.size = new Vector3(size, 260f, size);
            surface.center = Vector3.zero;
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
            // Re-check periodically in case tiles finished after the settlement spawned.
            if (Time.frameCount % 30 == 0) TryBakePending();
        }
    }
}
