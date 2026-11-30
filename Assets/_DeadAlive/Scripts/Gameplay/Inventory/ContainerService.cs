using System;
using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.Items;
using UnityEngine;

namespace DeadAlive.Gameplay.Inventory
{
    /// <summary>
    /// Server-side registry of every item container (pockets, backpacks, loot containers, corpses).
    /// Creates items with unique IDs, computes recursive weights and serializes containers for saves.
    /// </summary>
    public class ContainerService : MonoBehaviour, ISaveable
    {
        public const uint WorldContainerBit = 0x80000000u;

        [Header("Data")]
        [SerializeField] private ItemDatabase _database;

        private readonly Dictionary<uint, GridContainer> _containers = new Dictionary<uint, GridContainer>();
        private readonly Dictionary<uint, int> _lastVersions = new Dictionary<uint, int>();
        private readonly Dictionary<uint, Func<Vector3>> _accessPoints = new Dictionary<uint, Func<Vector3>>();
        private readonly HashSet<uint> _persistentWorldContainers = new HashSet<uint>();
        private readonly List<uint> _dirty = new List<uint>();
        private uint _nextUid = 1;

        public static ContainerService Instance { get; private set; }
        public ItemDatabase Database => _database;
        public string SaveId => "containers";

        /// <summary>Raised (server) once per frame for every container whose contents changed.</summary>
        public event Action<uint> ContainerChanged;

        private void Awake()
        {
            Instance = this;
            if (_database != null) _database.MakeActive();
            Services.Register(this);
            SaveRegistry.Register(this);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Services.Unregister(this);
            SaveRegistry.Unregister(this);
        }

        #region Items
        public uint AllocateUid()
        {
            uint id = _nextUid++;
            if (_nextUid >= WorldContainerBit) _nextUid = 1;
            return id;
        }

        public ItemInstance CreateItem(ItemDefinition def, int count = 1, float conditionNormalized = 1f, float chargeNormalized = 1f)
        {
            if (def == null) return ItemInstance.Empty;
            int index = _database.IndexOf(def);
            if (index < 0) { Debug.LogError($"[ContainerService] Item '{def.id}' is not in the ItemDatabase."); return ItemInstance.Empty; }
            var item = new ItemInstance
            {
                uid = AllocateUid(),
                defIndex = (ushort)index,
                count = (ushort)Mathf.Clamp(count, 1, Mathf.Max(1, def.maxStack)),
                condition = def.maxCondition * Mathf.Clamp01(conditionNormalized),
                charge = def.maxCharge * Mathf.Clamp01(chargeNormalized)
            };
            if (def.HasContainer) CreateContainer(item.uid, def.containerSize.x, def.containerSize.y, def.displayName);
            return item;
        }

        /// <summary>Splits <paramref name="amount"/> off a stack into a new instance (new uid).</summary>
        public ItemInstance CloneForSplit(ItemInstance source, int amount)
        {
            var copy = source;
            copy.uid = AllocateUid();
            copy.count = (ushort)amount;
            return copy;
        }

        /// <summary>Destroys an item and (recursively) any container it owns.</summary>
        public void DestroyItem(ItemInstance item)
        {
            if (_containers.TryGetValue(item.uid, out var c))
            {
                foreach (var e in c.Entries) DestroyItem(e.item);
                RemoveContainer(item.uid);
            }
        }

        public float WeightOf(ItemInstance item)
        {
            var def = _database.Get(item.defIndex);
            float w = def != null ? def.weightKg * item.count : 0f;
            if (_containers.TryGetValue(item.uid, out var c)) w += c.ShallowWeight(WeightOf);
            return w;
        }
        #endregion

        #region Containers
        public GridContainer CreateContainer(uint id, int w, int h, string label)
        {
            if (_containers.TryGetValue(id, out var existing)) return existing;
            var c = new GridContainer(id, w, h, label);
            _containers[id] = c;
            _lastVersions[id] = c.Version;
            return c;
        }

        public GridContainer Get(uint id) => _containers.TryGetValue(id, out var c) ? c : null;
        public bool Exists(uint id) => _containers.ContainsKey(id);

        public void RemoveContainer(uint id)
        {
            _containers.Remove(id);
            _lastVersions.Remove(id);
            _accessPoints.Remove(id);
            _persistentWorldContainers.Remove(id);
        }

        public static uint WorldContainerId(uint stableId) => stableId | WorldContainerBit;

        /// <summary>World container keyed by a stable world ID (loot containers). Saved with the world.</summary>
        public GridContainer GetOrCreateWorldContainer(uint stableId, int w, int h, string label, out bool created)
        {
            uint id = WorldContainerId(stableId);
            created = !_containers.ContainsKey(id);
            var c = CreateContainer(id, w, h, label);
            _persistentWorldContainers.Add(id);
            return c;
        }

        /// <summary>Registers where a container can be accessed from (for distance validation).</summary>
        public void SetAccessPoint(uint containerId, Func<Vector3> position) => _accessPoints[containerId] = position;
        public void ClearAccessPoint(uint containerId) => _accessPoints.Remove(containerId);

        public bool TryGetAccessPoint(uint containerId, out Vector3 pos)
        {
            if (_accessPoints.TryGetValue(containerId, out var f) && f != null) { pos = f(); return true; }
            pos = default;
            return false;
        }

        private void LateUpdate()
        {
            _dirty.Clear();
            foreach (var kv in _containers)
            {
                if (!_lastVersions.TryGetValue(kv.Key, out int v) || v != kv.Value.Version)
                {
                    _lastVersions[kv.Key] = kv.Value.Version;
                    _dirty.Add(kv.Key);
                }
            }
            foreach (var id in _dirty) ContainerChanged?.Invoke(id);
        }
        #endregion

        #region Serialization
        /// <summary>Captures a container and all nested contents into a flat list (parent indices express nesting).</summary>
        public ContainerSaveData CaptureContainer(GridContainer c)
        {
            var data = new ContainerSaveData { w = c.Width, h = c.Height };
            AppendEntries(c, -1, data);
            return data;
        }

        private void AppendEntries(GridContainer c, int parent, ContainerSaveData data)
        {
            foreach (var e in c.Entries)
            {
                var s = CaptureItem(e.item);
                s.x = e.x; s.y = e.y; s.rotated = e.rotated; s.parent = parent;
                data.items.Add(s);
                int self = data.items.Count - 1;
                if (_containers.TryGetValue(e.item.uid, out var nested)) AppendEntries(nested, self, data);
            }
        }

        /// <summary>Captures a single item (without contents – use <see cref="CaptureItemContents"/> for storage items).</summary>
        public ItemSaveData CaptureItem(ItemInstance item)
        {
            var def = _database.Get(item.defIndex);
            return new ItemSaveData { id = def != null ? def.id : string.Empty, uid = item.uid, count = item.count, condition = item.condition, charge = item.charge };
        }

        /// <summary>Contents of a storage item (backpack...), or null.</summary>
        public ContainerSaveData CaptureItemContents(ItemInstance item) =>
            _containers.TryGetValue(item.uid, out var c) ? CaptureContainer(c) : null;

        /// <summary>Recreates an item (keeping its uid). Storage items get an empty container, optionally filled from <paramref name="contents"/>.</summary>
        public ItemInstance RestoreItem(ItemSaveData s, ContainerSaveData contents = null)
        {
            if (s == null) return ItemInstance.Empty;
            int index = _database.IndexOf(s.id);
            if (index < 0) { Debug.LogWarning($"[ContainerService] Unknown item id '{s.id}' in save – skipped."); return ItemInstance.Empty; }
            var def = _database.Get(index);
            uint uid = s.uid != 0 && !_containers.ContainsKey(s.uid) ? s.uid : AllocateUid();
            if (uid >= _nextUid && uid < WorldContainerBit) _nextUid = uid + 1;
            var item = new ItemInstance { uid = uid, defIndex = (ushort)index, count = (ushort)Mathf.Max(1, s.count), condition = s.condition, charge = s.charge };
            if (def.HasContainer)
            {
                var c = CreateContainer(uid, def.containerSize.x, def.containerSize.y, def.displayName);
                if (contents != null && contents.items != null && contents.items.Count > 0) RestoreInto(c, contents);
            }
            return item;
        }

        /// <summary>Restores a flat container save (including nested storage) into <paramref name="c"/>.</summary>
        public void RestoreInto(GridContainer c, ContainerSaveData data)
        {
            c.Clear();
            if (data?.items == null) return;
            var created = new ItemInstance[data.items.Count];
            for (int i = 0; i < data.items.Count; i++) created[i] = RestoreItem(data.items[i]);
            for (int i = 0; i < data.items.Count; i++)
            {
                var item = created[i];
                if (item.IsEmpty) continue;
                var s = data.items[i];
                GridContainer target = c;
                if (s.parent >= 0 && s.parent < created.Length && !created[s.parent].IsEmpty)
                    target = Get(created[s.parent].uid) ?? c;
                if (!target.TryPlace(item, s.x, s.y, s.rotated) && target.TryAutoPlace(ref item) != 0 && target != c)
                    c.TryAutoPlace(ref item);
            }
        }

        [Serializable]
        private class WorldContainersSave
        {
            public uint nextUid;
            public List<uint> ids = new List<uint>();
            public List<ContainerSaveData> data = new List<ContainerSaveData>();
        }

        public string CaptureState()
        {
            var s = new WorldContainersSave { nextUid = _nextUid };
            foreach (var id in _persistentWorldContainers)
            {
                if (!_containers.TryGetValue(id, out var c)) continue;
                s.ids.Add(id);
                s.data.Add(CaptureContainer(c));
            }
            return JsonUtility.ToJson(s);
        }

        public void RestoreState(string json)
        {
            var s = JsonUtility.FromJson<WorldContainersSave>(json);
            if (s == null) return;
            _nextUid = Math.Max(_nextUid, s.nextUid);
            for (int i = 0; i < s.ids.Count && i < s.data.Count; i++)
            {
                var c = CreateContainer(s.ids[i], s.data[i].w, s.data[i].h, null);
                _persistentWorldContainers.Add(s.ids[i]);
                RestoreInto(c, s.data[i]);
            }
        }
        #endregion
    }
}
