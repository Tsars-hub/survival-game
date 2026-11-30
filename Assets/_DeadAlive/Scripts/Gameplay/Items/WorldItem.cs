using System.Collections.Generic;
using DeadAlive.Gameplay.Interaction;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Player;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Items
{
    /// <summary>
    /// An item physically lying in the world. Server-simulated rigidbody; the visual is built from the item's worldPrefab.
    /// Items that own a container (backpacks) keep their contents while on the ground.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class WorldItem : NetworkBehaviour, IInteractable
    {
        [Header("References")]
        [SerializeField] private Transform _visualRoot;
        [SerializeField] private BoxCollider _collider;

        private readonly NetworkVariable<ItemInstance> _item = new NetworkVariable<ItemInstance>();
        private Rigidbody _rb;
        private GameObject _visual;
        private int _visualDef = -1;

        private static readonly List<WorldItem> _all = new List<WorldItem>();
        public static IReadOnlyList<WorldItem> All => _all;

        public ItemInstance Item => _item.Value;
        public InteractTarget Target => InteractTarget.FromBehaviour(this);
        public Vector3 InteractionPoint => _collider != null ? _collider.bounds.center : transform.position;

        private void Awake() => _rb = GetComponent<Rigidbody>();

        public override void OnNetworkSpawn()
        {
            _all.Add(this);
            _item.OnValueChanged += OnItemChanged;
            _rb.isKinematic = !IsServer;
            RebuildVisual();
        }

        public override void OnNetworkDespawn()
        {
            _all.Remove(this);
            _item.OnValueChanged -= OnItemChanged;
        }

        private void OnItemChanged(ItemInstance a, ItemInstance b) => RebuildVisual();

        /// <summary>Server: set the item before/after spawning.</summary>
        public void ServerSetItem(ItemInstance item)
        {
            _item.Value = item;
            RebuildVisual();
        }

        private void RebuildVisual()
        {
            var item = _item.Value;
            if (item.IsEmpty || item.defIndex == _visualDef) return;
            _visualDef = item.defIndex;
            if (_visual != null) Destroy(_visual);
            var def = item.Def;
            if (def == null || def.worldPrefab == null) return;
            _visual = Instantiate(def.worldPrefab, _visualRoot);
            _visual.transform.localPosition = Vector3.zero;
            _visual.transform.localRotation = Quaternion.identity;
            foreach (var c in _visual.GetComponentsInChildren<Collider>()) Destroy(c);
            foreach (var r in _visual.GetComponentsInChildren<Rigidbody>()) Destroy(r);

            // Fit the collider to the visual bounds.
            var renderers = _visual.GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0 && _collider != null)
            {
                var b = renderers[0].bounds;
                foreach (var r in renderers) b.Encapsulate(r.bounds);
                _collider.center = transform.InverseTransformPoint(b.center);
                var size = transform.InverseTransformVector(b.size);
                _collider.size = new Vector3(Mathf.Max(0.08f, Mathf.Abs(size.x)), Mathf.Max(0.08f, Mathf.Abs(size.y)), Mathf.Max(0.08f, Mathf.Abs(size.z)));
            }
            if (IsServer && def != null) _rb.mass = Mathf.Max(0.1f, def.weightKg);
        }

        public string GetPrompt(PlayerCharacter player)
        {
            var def = _item.Value.Def;
            if (def == null) return "Pick up";
            return _item.Value.count > 1 ? $"Pick up {def.displayName} ({_item.Value.count})" : $"Pick up {def.displayName}";
        }

        public float GetHoldDuration(PlayerCharacter player) => 0f;
        public bool CanInteract(PlayerCharacter player) => !_item.Value.IsEmpty;

        public void ServerInteract(PlayerCharacter player)
        {
            var inv = player.GetComponent<PlayerInventory>();
            if (inv != null) inv.ServerPickup(this, 0, 0, 0, false, true);
        }

        /// <summary>Server: removes this world item without destroying its item data (it moved into a container).</summary>
        public void ServerConsume()
        {
            _item.Value = ItemInstance.Empty;
            NetworkObject.Despawn(true);
        }

        /// <summary>Server: update the remaining stack after a partial pickup.</summary>
        public void ServerSetCount(int count)
        {
            var i = _item.Value;
            i.count = (ushort)count;
            _item.Value = i;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _all.Clear();
    }
}
