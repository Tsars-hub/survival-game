using DeadAlive.Core;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Player;
using UnityEngine;

namespace DeadAlive.Gameplay.Interaction
{
    /// <summary>A bed or couch the player can sleep on (recovers fatigue faster than sleeping on the ground).</summary>
    public class SleepSpot : MonoBehaviour, IInteractable, IStableIdentity
    {
        [SerializeField] private string _label = "Bed";
        [SerializeField] private float _holdTime = 1f;

        private uint _id;
        public uint StableId => _id;
        public InteractTarget Target => InteractTarget.FromStable(_id);
        public Vector3 InteractionPoint => transform.position + Vector3.up * 0.5f;

        public void SetStableId(uint id)
        {
            InteractableRegistry.Unregister(_id, this);
            _id = id;
            InteractableRegistry.Register(_id, this);
        }

        private void OnDisable() => InteractableRegistry.Unregister(_id, this);

        public string GetPrompt(PlayerCharacter p) => $"Sleep in {_label}";
        public float GetHoldDuration(PlayerCharacter p) => _holdTime;
        public bool CanInteract(PlayerCharacter p) => true;

        public void ServerInteract(PlayerCharacter p)
        {
            var inv = p.GetComponent<PlayerInventory>();
            if (inv != null) inv.TrySleep();
        }
    }
}
