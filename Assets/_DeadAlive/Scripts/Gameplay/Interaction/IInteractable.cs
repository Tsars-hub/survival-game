using System.Collections.Generic;
using DeadAlive.Gameplay.Player;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Interaction
{
    /// <summary>Something the player can look at and interact with (doors, containers, items, beds...).</summary>
    public interface IInteractable
    {
        /// <summary>Prompt shown under the crosshair, e.g. "Open Door".</summary>
        string GetPrompt(PlayerCharacter player);
        /// <summary>Seconds the interact key must be held (0 = instant).</summary>
        float GetHoldDuration(PlayerCharacter player);
        bool CanInteract(PlayerCharacter player);
        /// <summary>Executed on the server after distance/line-of-sight validation.</summary>
        void ServerInteract(PlayerCharacter player);
        Vector3 InteractionPoint { get; }
        /// <summary>How the server finds this interactable from a client request.</summary>
        InteractTarget Target { get; }
    }

    public enum InteractTargetKind : byte { None, NetworkObject, Stable }

    /// <summary>Network-serializable reference to an interactable (NetworkObject id or stable world id).</summary>
    public struct InteractTarget : INetworkSerializable
    {
        public InteractTargetKind kind;
        public ulong networkObjectId;
        public ushort behaviourIndex;
        public uint stableId;

        public static InteractTarget FromStable(uint id) => new InteractTarget { kind = InteractTargetKind.Stable, stableId = id };
        public static InteractTarget FromBehaviour(NetworkBehaviour b) => new InteractTarget
        {
            kind = InteractTargetKind.NetworkObject, networkObjectId = b.NetworkObjectId, behaviourIndex = b.NetworkBehaviourId
        };

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref kind);
            s.SerializeValue(ref networkObjectId);
            s.SerializeValue(ref behaviourIndex);
            s.SerializeValue(ref stableId);
        }

        public IInteractable Resolve()
        {
            switch (kind)
            {
                case InteractTargetKind.Stable:
                    return InteractableRegistry.Get(stableId);
                case InteractTargetKind.NetworkObject:
                    var nm = NetworkManager.Singleton;
                    if (nm == null || !nm.SpawnManager.SpawnedObjects.TryGetValue(networkObjectId, out var no)) return null;
                    return no.GetNetworkBehaviourAtOrderIndex(behaviourIndex) as IInteractable;
            }
            return null;
        }
    }

    /// <summary>Lookup for stable-ID interactables (non-NetworkObject world objects such as doors and loot containers).</summary>
    public static class InteractableRegistry
    {
        private static readonly Dictionary<uint, IInteractable> _byId = new Dictionary<uint, IInteractable>();

        public static void Register(uint id, IInteractable i) { if (id != 0) _byId[id] = i; }
        public static void Unregister(uint id, IInteractable i) { if (_byId.TryGetValue(id, out var cur) && cur == i) _byId.Remove(id); }
        public static IInteractable Get(uint id) => _byId.TryGetValue(id, out var i) ? i : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _byId.Clear();
    }
}
