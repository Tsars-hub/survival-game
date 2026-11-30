using DeadAlive.Core;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Player;
using UnityEngine;
using UnityEngine.AI;

namespace DeadAlive.Gameplay.Interaction
{
    /// <summary>
    /// Hinged door. Not a NetworkObject: its state lives in WorldObjectStates keyed by a deterministic stable ID.
    /// Locked doors can be forced open with a held melee weapon (loud).
    /// </summary>
    public class Door : MonoBehaviour, IInteractable, IStableIdentity
    {
        public const byte OpenBit = 1, ForcedBit = 2;

        [Header("References")]
        [Tooltip("Pivot transform rotated around Y to open the door.")]
        [SerializeField] private Transform _hinge;
        [SerializeField] private NavMeshObstacle _obstacle;

        [Header("Settings")]
        [SerializeField] private float _openAngle = 100f;
        [SerializeField] private float _openSpeed = 220f;
        [Tooltip("Chance (deterministic per door) that this door spawns locked.")]
        [Range(0, 1)] [SerializeField] private float _lockedChance = 0.15f;
        [SerializeField] private float _forceTime = 4f;
        [SerializeField] private float _forceNoiseRadius = 30f;
        [SerializeField] private float _doorNoiseRadius = 6f;

        private uint _id;
        private byte _state;
        private bool _locked;
        private float _currentAngle;

        public uint StableId => _id;
        public bool IsOpen => (_state & OpenBit) != 0;
        public bool IsLocked => _locked && (_state & ForcedBit) == 0;
        public InteractTarget Target => InteractTarget.FromStable(_id);
        public Vector3 InteractionPoint => _hinge != null ? _hinge.position + _hinge.rotation * new Vector3(0.5f, 1f, 0f) : transform.position;

        public void SetStableId(uint id)
        {
            InteractableRegistry.Unregister(_id, this);
            _id = id;
            _locked = new DeterministicRandom(StableHash.Combine(id, (uint)GameSession.Settings.worldSeed)).Chance(_lockedChance);
            InteractableRegistry.Register(_id, this);
            if (WorldObjectStates.Instance != null) Apply(WorldObjectStates.Instance.Get(_id), true);
        }

        private void OnEnable() => WorldObjectStates.StateChanged += OnStateChanged;

        private void OnDisable()
        {
            WorldObjectStates.StateChanged -= OnStateChanged;
            InteractableRegistry.Unregister(_id, this);
        }

        private void OnStateChanged(uint id, byte state) { if (id == _id) Apply(state, false); }

        private void Apply(byte state, bool instant)
        {
            _state = state;
            if (instant) { _currentAngle = IsOpen ? _openAngle : 0f; UpdateHinge(); }
        }

        private void Update()
        {
            float target = IsOpen ? _openAngle : 0f;
            if (Mathf.Approximately(_currentAngle, target)) return;
            _currentAngle = Mathf.MoveTowards(_currentAngle, target, _openSpeed * Time.deltaTime);
            UpdateHinge();
        }

        private void UpdateHinge()
        {
            if (_hinge != null) _hinge.localRotation = Quaternion.Euler(0f, _currentAngle, 0f);
        }

        private static bool HasForceTool(PlayerCharacter p)
        {
            var inv = PlayerInventory.Local != null && p == PlayerCharacter.Local ? PlayerInventory.Local : p.GetComponent<PlayerInventory>();
            var held = inv != null ? inv.HeldDefinition : null;
            return held != null && held.isMeleeWeapon;
        }

        public string GetPrompt(PlayerCharacter p)
        {
            if (IsLocked) return HasForceTool(p) ? "Force Door (loud)" : "Locked (hold a melee weapon to force)";
            return IsOpen ? "Close Door" : "Open Door";
        }

        public float GetHoldDuration(PlayerCharacter p) => IsLocked ? _forceTime : 0f;
        public bool CanInteract(PlayerCharacter p) => !IsLocked || HasForceTool(p);

        public void ServerInteract(PlayerCharacter p)
        {
            var states = WorldObjectStates.Instance;
            if (states == null) return;
            byte s = states.Get(_id);
            if (IsLocked)
            {
                if (!HasForceTool(p)) return;
                s |= ForcedBit | OpenBit;
                NoiseSystem.Emit(new NoiseEvent(transform.position, _forceNoiseRadius, NoiseType.Impact, gameObject));
            }
            else
            {
                s ^= OpenBit;
                NoiseSystem.Emit(new NoiseEvent(transform.position, _doorNoiseRadius, NoiseType.Door, gameObject));
            }
            states.ServerSet(_id, s);
        }
    }
}
