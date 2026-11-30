using System.Collections.Generic;
using System.Diagnostics;
using DeadAlive.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace DeadAlive.World
{
    /// <summary>
    /// Builds settlement lots over several frames (nearest lots first). Prefab lots instantiate catalog prefabs,
    /// generated lots run the <see cref="BuildingGenerator"/>. Interactables get deterministic stable IDs
    /// hash(settlement, lot, componentOrder) – identical on every peer.
    /// </summary>
    public sealed class BuildingFactory
    {
        public struct Job { public int settlementId; public int lotIndex; public float priority; }

        private readonly List<Job> _queue = new List<Job>();
        private readonly Stopwatch _sw = new Stopwatch();
        private readonly BuildingCatalog _catalog;
        private readonly BuildingLibrary _library;

        /// <summary>Raised after a lot was built: (settlementId, lotIndex, building).</summary>
        public event System.Action<int, int, GameObject> LotBuilt;

        public BuildingFactory(BuildingCatalog catalog, BuildingLibrary library)
        {
            _catalog = catalog;
            _library = library;
        }

        public int Pending => _queue.Count;
        public int PendingFor(int settlementId) { int n = 0; foreach (var j in _queue) if (j.settlementId == settlementId) n++; return n; }

        public void Enqueue(int settlementId, int lotIndex, float priority) =>
            _queue.Add(new Job { settlementId = settlementId, lotIndex = lotIndex, priority = priority });

        public void Cancel(int settlementId) => _queue.RemoveAll(j => j.settlementId == settlementId);

        /// <summary>Builds queued lots until <paramref name="budgetMs"/> is used (at least one per call).</summary>
        public void Pump(float budgetMs, System.Func<int, (SettlementData data, Transform root)> resolve)
        {
            if (_queue.Count == 0) return;
            _queue.Sort((a, b) => a.priority != b.priority ? a.priority.CompareTo(b.priority) : a.lotIndex.CompareTo(b.lotIndex));
            _sw.Restart();
            while (_queue.Count > 0)
            {
                var job = _queue[0];
                _queue.RemoveAt(0);
                var (data, root) = resolve(job.settlementId);
                if (data != null && root != null && job.lotIndex < data.lots.Count)
                {
                    var go = BuildLot(data, job.lotIndex, root);
                    if (go != null) LotBuilt?.Invoke(job.settlementId, job.lotIndex, go);
                }
                if (_sw.Elapsed.TotalMilliseconds >= budgetMs) break;
            }
        }

        public GameObject BuildLot(SettlementData s, int lotIndex, Transform parent)
        {
            var lot = s.lots[lotIndex];
            GameObject go = null;
            if (lot.kind == LotKind.Generated)
            {
                var arch = _library != null ? _library.Get(lot.buildingId) : null;
                if (arch == null || _library.kit == null) { Debug.LogWarning($"[BuildingFactory] Missing archetype '{lot.buildingId}'."); return null; }
                go = BuildingGenerator.Build(arch, lot, _library.kit, parent, out _);
            }
            else
            {
                var entry = _catalog != null ? _catalog.Get(lot.buildingId) : null;
                if (entry == null || entry.prefab == null) { Debug.LogWarning($"[BuildingFactory] Missing building prefab '{lot.buildingId}'."); return null; }
                go = Object.Instantiate(entry.prefab, lot.position, Quaternion.Euler(0, lot.yaw, 0), parent);
            }
            go.name = $"{lot.buildingId}_{lotIndex}";
            AssignStableIds(go, s.id, lotIndex);
            return go;
        }

        /// <summary>IDs = hash(settlement, lot, component order). Identical on all peers because generation is deterministic.</summary>
        public static void AssignStableIds(GameObject building, int settlementId, int lotIndex)
        {
            var ids = building.GetComponentsInChildren<IStableIdentity>(true);
            for (int k = 0; k < ids.Length; k++)
            {
                uint id = StableHash.Combine(settlementId + 1, lotIndex + 1, k + 1);
                if (id == 0) id = 1;
                ids[k].SetStableId(id);
            }
        }
    }
}
