using DeadAlive.Core;
using DeadAlive.Gameplay.Survival;
using DeadAlive.World;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Player
{
    /// <summary>
    /// Owner-authoritative CharacterController movement (NetworkTransform in Owner mode). The server derives
    /// noise and stamina usage from replicated state; fall damage is reported to the server.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerMotor : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private Transform _cameraPivot;
        [SerializeField] private PlayerInputHandler _input;
        [SerializeField] private SurvivalStats _stats;

        [Header("Speeds (m/s)")]
        [SerializeField] private float _jogSpeed = 3.5f;
        [SerializeField] private float _sprintSpeed = 5.5f;
        [SerializeField] private float _crouchSpeed = 1.3f;
        [SerializeField] private float _acceleration = 12f;

        [Header("Jump & Gravity")]
        [SerializeField] private float _jumpHeight = 1.0f;
        [SerializeField] private float _gravity = -19.6f;
        [Tooltip("Landing speed above which fall damage applies.")]
        [SerializeField] private float _fallDamageSpeed = 11f;
        [SerializeField] private float _fallDamagePerMs = 9f;

        [Header("Crouch")]
        [SerializeField] private float _standHeight = 1.8f;
        [SerializeField] private float _crouchHeight = 1.15f;
        [SerializeField] private float _standEyeHeight = 1.65f;
        [SerializeField] private float _crouchEyeHeight = 1.0f;

        [Header("Look")]
        [SerializeField] private float _mouseSensitivity = 0.12f;
        [SerializeField] private float _stickSensitivity = 140f;
        [SerializeField] private float _minPitch = -85f;
        [SerializeField] private float _maxPitch = 85f;

        [Header("Noise")]
        [SerializeField] private float _sprintNoiseRadius = 22f;
        [SerializeField] private float _jogNoiseRadius = 11f;
        [SerializeField] private float _crouchNoiseRadius = 2.5f;

        private readonly NetworkVariable<bool> _crouching = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        private readonly NetworkVariable<bool> _sprinting = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        private readonly NetworkVariable<float> _pitch = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        private CharacterController _cc;
        private Vector3 _velocity;
        private float _verticalSpeed;
        private float _pitchLocal;
        private bool _waitingForGround = true;
        private float _noiseTimer;
        private Vector3 _lastNoisePos;
        private WorldStreamer _streamer;

        public bool IsCrouching => _crouching.Value;
        public bool IsSprinting => _sprinting.Value;
        public bool IsGroundedAndReady => !_waitingForGround && _cc.isGrounded;
        public Transform CameraPivot => _cameraPivot;
        public float Pitch => IsOwner ? _pitchLocal : _pitch.Value;
        public float CurrentSpeed { get; private set; }
        public bool MovementLocked { get; set; }

        private void Awake() => _cc = GetComponent<CharacterController>();

        public override void OnNetworkSpawn()
        {
            _streamer = Services.Get<WorldStreamer>();
            _waitingForGround = true;
            _lastNoisePos = transform.position;
            if (!IsOwner) return;
            _input.JumpPressed += OnJump;
            _input.CrouchPressed += OnCrouch;
        }

        public override void OnNetworkDespawn()
        {
            if (!IsOwner || _input == null) return;
            _input.JumpPressed -= OnJump;
            _input.CrouchPressed -= OnCrouch;
        }

        private void Update()
        {
            if (!IsSpawned) return;
            if (IsServer) ServerUpdateNoise();
            if (IsOwner) OwnerUpdate();
            else ApplyRemotePose();
        }

        private void OwnerUpdate()
        {
            if (_waitingForGround)
            {
                if (_streamer == null) _streamer = Services.Get<WorldStreamer>();
                if (_streamer != null && _streamer.IsReadyAt(transform.position)) SnapToGround();
                return;
            }

            bool dead = _stats != null && _stats.IsDead;
            bool sleeping = _stats != null && _stats.HasFlag(StatusFlags.Sleeping);
            if (sleeping && _input.Move.sqrMagnitude > 0.1f) RequestWakeRpc();
            bool locked = dead || sleeping || MovementLocked;

            if (!locked) UpdateLook();
            UpdateCrouchShape();

            Vector2 move = locked ? Vector2.zero : _input.Move;
            bool canSprint = _stats == null || (!_stats.HasFlag(StatusFlags.NoSprint) && _stats.Get(StatType.Stamina) > 1f);
            bool sprint = !locked && _input.SprintHeld && move.y > 0.1f && !_crouching.Value && canSprint;
            if (_sprinting.Value != sprint) _sprinting.Value = sprint;

            float speed = _crouching.Value ? _crouchSpeed : sprint ? _sprintSpeed : _jogSpeed;
            if (_stats != null) speed *= _stats.MoveSpeedMul;
            Vector3 wish = (transform.right * move.x + transform.forward * move.y);
            if (wish.sqrMagnitude > 1f) wish.Normalize();
            Vector3 target = wish * speed;
            float accel = _cc.isGrounded ? _acceleration : _acceleration * 0.25f;
            _velocity = Vector3.MoveTowards(_velocity, target, accel * Time.deltaTime);

            bool wasGrounded = _cc.isGrounded;
            if (wasGrounded && _verticalSpeed < 0f) _verticalSpeed = -2f;
            _verticalSpeed += _gravity * Time.deltaTime;
            float fallSpeed = -_verticalSpeed;
            _cc.Move((_velocity + Vector3.up * _verticalSpeed) * Time.deltaTime);
            if (!wasGrounded && _cc.isGrounded && fallSpeed > _fallDamageSpeed)
                ReportFallRpc(fallSpeed);

            Vector3 flat = _cc.velocity; flat.y = 0f;
            CurrentSpeed = flat.magnitude;

            // Safety: fell through the world (e.g. tile unloaded) -> re-snap.
            if (transform.position.y < -50f) _waitingForGround = true;
        }

        private void UpdateLook()
        {
            Vector2 look = _input.Look;
            float scale = (_input.LookIsMouse ? _mouseSensitivity : _stickSensitivity * Time.deltaTime) * GameSettings.MouseSensitivity;
            float invert = GameSettings.InvertY ? -1f : 1f;
            transform.Rotate(0f, look.x * scale, 0f, Space.Self);
            _pitchLocal = Mathf.Clamp(_pitchLocal - look.y * scale * invert, _minPitch, _maxPitch);
            _cameraPivot.localRotation = Quaternion.Euler(_pitchLocal, 0f, 0f);
            if (Mathf.Abs(_pitch.Value - _pitchLocal) > 1f) _pitch.Value = _pitchLocal;
        }

        private void ApplyRemotePose()
        {
            _cameraPivot.localRotation = Quaternion.Euler(_pitch.Value, 0f, 0f);
            UpdateCrouchShape();
        }

        private void UpdateCrouchShape()
        {
            float h = _crouching.Value ? _crouchHeight : _standHeight;
            _cc.height = Mathf.MoveTowards(_cc.height, h, Time.deltaTime * 4f);
            _cc.center = new Vector3(0f, _cc.height * 0.5f, 0f);
            var p = _cameraPivot.localPosition;
            p.y = Mathf.MoveTowards(p.y, _crouching.Value ? _crouchEyeHeight : _standEyeHeight, Time.deltaTime * 4f);
            _cameraPivot.localPosition = p;
        }

        private void OnJump()
        {
            if (_waitingForGround || !_cc.isGrounded || _crouching.Value) return;
            if (_stats != null && (_stats.IsDead || _stats.Get(StatType.Stamina) < _stats.Config.jumpStaminaCost * 0.5f)) return;
            _verticalSpeed = Mathf.Sqrt(_jumpHeight * -2f * _gravity);
            UseStaminaRpc(_stats != null ? _stats.Config.jumpStaminaCost : 0f);
        }

        private void OnCrouch()
        {
            if (_crouching.Value)
            {
                // Only stand up if there is headroom.
                Vector3 bottom = transform.position + Vector3.up * (_cc.radius + 0.05f);
                if (Physics.SphereCast(bottom, _cc.radius * 0.9f, Vector3.up, out _, _standHeight - _cc.radius, ~LayerMask.GetMask("Player"), QueryTriggerInteraction.Ignore)) return;
            }
            _crouching.Value = !_crouching.Value;
        }

        private void SnapToGround()
        {
            Vector3 p = transform.position;
            if (Physics.Raycast(new Vector3(p.x, 1000f, p.z), Vector3.down, out var hit, 2000f, ~LayerMask.GetMask("Player"), QueryTriggerInteraction.Ignore))
                p.y = hit.point.y + 0.1f;
            _cc.enabled = false;
            transform.position = p;
            _cc.enabled = true;
            _verticalSpeed = 0f;
            _velocity = Vector3.zero;
            _waitingForGround = false;
        }

        /// <summary>Server: move this player (respawn, admin teleport). Executed by the owning client.</summary>
        public void ServerTeleport(Vector3 position)
        {
            if (!IsServer) return;
            TeleportRpc(position);
        }

        [Rpc(SendTo.Owner)]
        private void TeleportRpc(Vector3 position)
        {
            _cc.enabled = false;
            transform.position = position;
            _cc.enabled = true;
            _velocity = Vector3.zero;
            _verticalSpeed = 0f;
            _waitingForGround = true; // re-snap once the terrain there has streamed in
        }

        [Rpc(SendTo.Server)]
        private void ReportFallRpc(float speed)
        {
            if (_stats == null) return;
            float dmg = (Mathf.Min(speed, 40f) - _fallDamageSpeed) * _fallDamagePerMs;
            if (dmg <= 0f) return;
            _stats.ApplyDamage(new DamageInfo { Amount = dmg, Type = DamageType.Fall, Point = transform.position, BleedChance = dmg > 30f ? 0.5f : 0f });
        }

        [Rpc(SendTo.Server)]
        private void UseStaminaRpc(float amount)
        {
            if (_stats != null) _stats.ServerTryUseStamina(Mathf.Clamp(amount, 0f, 30f));
        }

        [Rpc(SendTo.Server)]
        private void RequestWakeRpc()
        {
            if (_stats != null) _stats.ServerSetSleeping(false);
        }

        /// <summary>Server: footstep noise derived from replicated movement (cheat-resistant, no RPC).</summary>
        private void ServerUpdateNoise()
        {
            if (_stats != null) _stats.ActivitySprinting = _sprinting.Value;
            _noiseTimer -= Time.deltaTime;
            if (_noiseTimer > 0f) return;
            _noiseTimer = 0.5f;
            Vector3 p = transform.position;
            float speed = Vector3.Distance(new Vector3(p.x, 0, p.z), new Vector3(_lastNoisePos.x, 0, _lastNoisePos.z)) / 0.5f;
            _lastNoisePos = p;
            if (speed < 0.6f) return;
            float radius = _crouching.Value ? _crouchNoiseRadius : speed > 4.2f ? _sprintNoiseRadius : _jogNoiseRadius;
            NoiseSystem.Emit(new NoiseEvent(p, radius, NoiseType.Footstep, gameObject));
        }
    }
}
