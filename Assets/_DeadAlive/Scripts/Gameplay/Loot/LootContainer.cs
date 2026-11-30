using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.Interaction;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Player;
using DeadAlive.World;
using UnityEngine;

namespace DeadAlive.Gameplay.Loot
{
    /// <summary>
    /// Furniture/storage that is searched once (loot rolled deterministically from world seed + stable ID),
    /// then behaves as a persistent shared container.
    /// </summary>
    public class LootContainer : MonoBehaviour, IInteractable, IStableIdentity
    {
        public const byte SearchedBit = 1;

        [Header("Container")]
        [SerializeField] private string _label = "Cabinet";
        [SerializeField] private Vector2Int _gridSize = new Vector2Int(4, 3);
        [SerializeField] private LootTable _lootTable;

        [Header("Interaction")]
        [SerializeField] private float _searchTime = 2.5f;
        [SerializeField] private float _openTime = 0.4f;
        [SerializeField] private float _searchNoiseRadius = 4f;

        private uint _id;

        public uint StableId => _id;
        public InteractTarget Target => InteractTarget.FromStable(_id);
        public Vector3 InteractionPoint => GetComponentInChildren<Collider>() is Collider c && c != null ? c.bounds.center : transform.position;
        public string Label => _label;
        public LootTable Table { get => _lootTable; set => _lootTable = value; }
        private bool IsSearched => WorldObjectStates.Instance != null && (WorldObjectStates.Instance.Get(_id) & SearchedBit) != 0;

        public void Configure(string label, Vector2Int size, LootTable table)
        {
            _label = label; _gridSize = size; _lootTable = table;
        }

        public void SetStableId(uint id)
        {
            InteractableRegistry.Unregister(_id, this);
            _id = id;
            InteractableRegistry.Register(_id, this);
            var service = ContainerService.Instance;
            if (service != null) service.SetAccessPoint(ContainerService.WorldContainerId(_id), () => this != null ? InteractionPoint : Vector3.positiveInfinity);
        }

        private void OnDisable()
        {
            InteractableRegistry.Unregister(_id, this);
            ContainerService.Instance?.ClearAccessPoint(ContainerService.WorldContainerId(_id));
        }

        public string GetPrompt(PlayerCharacter p) => IsSearched ? $"Open {_label}" : $"Search {_label}";
        public float GetHoldDuration(PlayerCharacter p) => IsSearched ? _openTime : _searchTime;
        public bool CanInteract(PlayerCharacter p) => true;

        public void ServerInteract(PlayerCharacter p)
        {
            var service = ContainerService.Instance;
            var inv = p.GetComponent<PlayerInventory>();
            if (service == null || inv == null) return;
            var c = service.GetOrCreateWorldContainer(_id, _gridSize.x, _gridSize.y, _label, out bool created);
            c.Label = _label;
            service.SetAccessPoint(c.Id, () => this != null ? InteractionPoint : Vector3.positiveInfinity);
            if (created) Fill(service, c);
            var states = WorldObjectStates.Instance;
            if (states != null && (states.Get(_id) & SearchedBit) == 0)
            {
                states.ServerSet(_id, (byte)(states.Get(_id) | SearchedBit));
                NoiseSystem.Emit(new NoiseEvent(transform.position, _searchNoiseRadius, NoiseType.Impact, gameObject));
            }
            inv.ServerOpenContainer(c.Id);
        }

        private void Fill(ContainerService service, GridContainer c)
        {
            if (_lootTable == null) return;
            var gen = Services.Get<WorldGenerator>();
            int tier = 0;
            if (gen != null) { var s = gen.GetSettlementAt(transform.position, 30f); if (s != null) tier = s.lootTier; }
            var rng = new DeterministicRandom(StableHash.Combine((uint)GameSession.Settings.worldSeed, _id));
            var rolls = new List<LootRoll>();
            _lootTable.Roll(ref rng, tier, GameSession.Settings.lootMultiplier, rolls);
            foreach (var r in rolls)
            {
                var item = service.CreateItem(r.item, r.count, r.condition, r.charge);
                if (item.IsEmpty) continue;
                if (c.TryAutoPlace(ref item) != 0) service.DestroyItem(item);
            }
        }
    }
}
