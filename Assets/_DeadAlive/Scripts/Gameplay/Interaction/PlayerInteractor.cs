using DeadAlive.Gameplay.Player;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Interaction
{
    /// <summary>
    /// Owner: raycasts from the camera, exposes the current prompt and hold progress for the HUD,
    /// and sends interaction requests. Server: validates range/line of sight and executes.
    /// </summary>
    public class PlayerInteractor : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private PlayerCharacter _player;
        [SerializeField] private PlayerInputHandler _input;

        [Header("Settings")]
        [SerializeField] private float _range = 2.6f;
        [SerializeField] private float _serverRangeTolerance = 1.2f;
        [SerializeField] private LayerMask _mask = ~0;

        private IInteractable _current;
        private float _holdTimer;
        private bool _holdConsumed;

        public IInteractable Current => _current;
        public string CurrentPrompt { get; private set; }
        public bool CurrentAvailable { get; private set; }
        /// <summary>0-1 while holding the interact key on a hold interaction, otherwise -1.</summary>
        public float HoldProgress { get; private set; } = -1f;

        private void Update()
        {
            if (!IsOwner || !IsSpawned) return;
            if (_player.Stats.IsDead || _input.GameplayBlocked) { Clear(); return; }

            var cam = Camera.main;
            if (cam == null) { Clear(); return; }

            IInteractable found = null;
            int playerLayer = LayerMask.NameToLayer("Player");
            int mask = _mask & ~(1 << playerLayer);
            var ray = new Ray(cam.transform.position, cam.transform.forward);
            // Third-person cameras sit behind the player: extend the ray by the camera-to-head distance.
            float extra = Vector3.Distance(cam.transform.position, _player.Motor.CameraPivot.position);
            if (Physics.Raycast(ray, out var hit, _range + extra, mask, QueryTriggerInteraction.Collide))
            {
                found = hit.collider.GetComponentInParent<IInteractable>();
                if (found != null && Vector3.Distance(_player.Motor.CameraPivot.position, hit.point) > _range + 0.3f) found = null;
            }

            if (found != _current) { _current = found; _holdTimer = 0f; _holdConsumed = false; }
            if (_current == null) { Clear(); return; }

            CurrentPrompt = _current.GetPrompt(_player);
            CurrentAvailable = _current.CanInteract(_player);
            float hold = _current.GetHoldDuration(_player);

            if (!CurrentAvailable) { HoldProgress = -1f; return; }
            if (hold <= 0f)
            {
                HoldProgress = -1f;
                if (_input.InteractPressedThisFrame) InteractRpc(_current.Target);
                return;
            }

            if (_input.InteractHeld && !_holdConsumed)
            {
                _holdTimer += Time.deltaTime;
                HoldProgress = Mathf.Clamp01(_holdTimer / hold);
                if (_holdTimer >= hold) { _holdConsumed = true; HoldProgress = -1f; InteractRpc(_current.Target); }
            }
            else
            {
                if (!_input.InteractHeld) _holdConsumed = false;
                _holdTimer = 0f;
                HoldProgress = -1f;
            }
        }

        private void Clear()
        {
            _current = null;
            CurrentPrompt = null;
            CurrentAvailable = false;
            HoldProgress = -1f;
            _holdTimer = 0f;
        }

        [Rpc(SendTo.Server)]
        private void InteractRpc(InteractTarget target)
        {
            if (_player.Stats.IsDead) return;
            var it = target.Resolve();
            if (it == null || !it.CanInteract(_player)) return;
            Vector3 eye = _player.Motor.CameraPivot.position;
            if (Vector3.Distance(eye, it.InteractionPoint) > _range + _serverRangeTolerance) return;
            it.ServerInteract(_player);
        }
    }
}
