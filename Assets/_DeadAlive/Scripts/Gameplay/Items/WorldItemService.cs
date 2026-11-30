using System;
using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.Inventory;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Items
{
    /// <summary>Server: spawns WorldItems and persists them with the world save.</summary>
    public class WorldItemService : MonoBehaviour, ISaveable
    {
        [Header("Prefabs")]
        [Tooltip("Generic networked WorldItem prefab (must be in the NetworkPrefabs list).")]
        [SerializeField] private WorldItem _worldItemPrefab;

        [Header("Limits")]
        [Tooltip("Maximum number of world items saved (oldest beyond this are skipped).")]
        [SerializeField] private int _maxSavedItems = 2000;

        public static WorldItemService Instance { get; private set; }
        public string SaveId => "worlditems";

        private void Awake()
        {
            Instance = this;
            SaveRegistry.Register(this);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            SaveRegistry.Unregister(this);
        }

        public WorldItem Spawn(ItemInstance item, Vector3 position, Quaternion rotation, Vector3 impulse = default)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || item.IsEmpty || _worldItemPrefab == null) return null;
            var wi = Instantiate(_worldItemPrefab, position, rotation);
            wi.ServerSetItem(item);
            wi.NetworkObject.Spawn(true);
            if (impulse != Vector3.zero) wi.GetComponent<Rigidbody>().AddForce(impulse, ForceMode.VelocityChange);
            return wi;
        }

        [Serializable]
        private class Save
        {
            public List<ItemSaveData> items = new List<ItemSaveData>();
            public List<ContainerSaveData> contents = new List<ContainerSaveData>();
            public List<Vector3> positions = new List<Vector3>();
            public List<Quaternion> rotations = new List<Quaternion>();
        }

        public string CaptureState()
        {
            var s = new Save();
            var cs = ContainerService.Instance;
            foreach (var wi in WorldItem.All)
            {
                if (wi == null || wi.Item.IsEmpty || s.items.Count >= _maxSavedItems) continue;
                s.items.Add(cs.CaptureItem(wi.Item));
                s.contents.Add(cs.CaptureItemContents(wi.Item) ?? new ContainerSaveData());
                s.positions.Add(wi.transform.position);
                s.rotations.Add(wi.transform.rotation);
            }
            return JsonUtility.ToJson(s);
        }

        public void RestoreState(string json)
        {
            var s = JsonUtility.FromJson<Save>(json);
            if (s == null) return;
            var cs = ContainerService.Instance;
            for (int i = 0; i < s.items.Count; i++)
            {
                var contents = s.contents != null && i < s.contents.Count ? s.contents[i] : null;
                var item = cs.RestoreItem(s.items[i], contents);
                if (item.IsEmpty) continue;
                var wi = Spawn(item, s.positions[i] + Vector3.up * 0.05f, s.rotations[i]);
                // Freeze until the terrain under the item has streamed in on the server.
                if (wi != null) wi.gameObject.AddComponent<WaitForGround>();
            }
        }

        /// <summary>Keeps a restored item kinematic until its terrain tile exists (prevents falling through the world).</summary>
        private class WaitForGround : MonoBehaviour
        {
            private Rigidbody _rb;
            private void Start() { _rb = GetComponent<Rigidbody>(); _rb.isKinematic = true; }
            private void Update()
            {
                var streamer = Services.Get<World.WorldStreamer>();
                if (streamer == null || !streamer.IsReadyAt(transform.position)) return;
                _rb.isKinematic = false;
                Destroy(this);
            }
        }
    }
}
