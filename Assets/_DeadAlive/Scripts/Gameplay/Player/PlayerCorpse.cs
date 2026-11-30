using System;
using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.Interaction;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Items;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Player
{
    /// <summary>Networked body left behind on death; holds the dead player's gear in a container.</summary>
    public class PlayerCorpse : NetworkBehaviour, IInteractable
    {
        [SerializeField] private Vector2Int _gridSize = new Vector2Int(8, 10);
        [Tooltip("Real seconds before the corpse (and its loot) disappears.")]
        [SerializeField] private float _lifetime = 3600f;

        private readonly NetworkVariable<FixedString64Bytes> _name = new NetworkVariable<FixedString64Bytes>();
        private float _spawnTime;

        public uint ContainerId { get; private set; }
        public float Age => Time.time - _spawnTime;
        public string OwnerName => _name.Value.ToString();
        public InteractTarget Target => InteractTarget.FromBehaviour(this);
        public Vector3 InteractionPoint => transform.position + Vector3.up * 0.3f;

        private static readonly List<PlayerCorpse> _all = new List<PlayerCorpse>();
        public static IReadOnlyList<PlayerCorpse> All => _all;

        /// <summary>Server: create the container (or reuse a restored one) before spawning.</summary>
        public GridContainer ServerInit(string ownerName, uint existingContainerId = 0, float age = 0f)
        {
            var cs = ContainerService.Instance;
            ContainerId = existingContainerId != 0 ? existingContainerId : cs.AllocateUid();
            var c = cs.CreateContainer(ContainerId, _gridSize.x, _gridSize.y, $"Body of {ownerName}");
            cs.SetAccessPoint(ContainerId, () => this != null ? InteractionPoint : Vector3.positiveInfinity);
            _name.Value = new FixedString64Bytes(ownerName);
            _spawnTime = Time.time - age;
            return c;
        }

        public override void OnNetworkSpawn() => _all.Add(this);

        public override void OnNetworkDespawn()
        {
            _all.Remove(this);
            if (!IsServer || ContainerService.Instance == null) return;
            var c = ContainerService.Instance.Get(ContainerId);
            if (c != null) foreach (var e in c.Entries) ContainerService.Instance.DestroyItem(e.item);
            ContainerService.Instance.RemoveContainer(ContainerId);
        }

        private void Update()
        {
            if (IsServer && IsSpawned && Age > _lifetime) NetworkObject.Despawn(true);
        }

        public string GetPrompt(PlayerCharacter p) => $"Search body of {OwnerName}";
        public float GetHoldDuration(PlayerCharacter p) => 1.5f;
        public bool CanInteract(PlayerCharacter p) => true;

        public void ServerInteract(PlayerCharacter p)
        {
            var inv = p.GetComponent<PlayerInventory>();
            if (inv != null) inv.ServerOpenContainer(ContainerId);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _all.Clear();
    }

    }
