using System;
using DeadAlive.Core;
using DeadAlive.Gameplay.Survival;
using DeadAlive.World;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Player
{
    /// <summary>
    /// Root component of the player prefab. Caches sibling components, registers with world streaming,
    /// and orchestrates death/respawn on the server.
    /// </summary>
    public class PlayerCharacter : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private PlayerMotor _motor;
        [SerializeField] private SurvivalStats _stats;
        [SerializeField] private PlayerInputHandler _input;
        [SerializeField] private PlayerCameraRig _cameraRig;
        [Tooltip("Visual body root (disabled when dead).")]
        [SerializeField] private GameObject _bodyVisual;

        private readonly NetworkVariable<FixedString64Bytes> _displayName = new NetworkVariable<FixedString64Bytes>();

        public static PlayerCharacter Local { get; private set; }
        public PlayerMotor Motor => _motor;
        public SurvivalStats Stats => _stats;
        public PlayerInputHandler Input => _input;
        public PlayerCameraRig CameraRig => _cameraRig;
        public string DisplayName => _displayName.Value.ToString();
        public string PlayerId { get; private set; }

        private static readonly System.Collections.Generic.List<PlayerCharacter> _all = new System.Collections.Generic.List<PlayerCharacter>();
        /// <summary>All spawned players on this peer.</summary>
        public static System.Collections.Generic.IReadOnlyList<PlayerCharacter> All => _all;

        /// <summary>Server hook: set by the spawn manager to compute respawn positions.</summary>
        public static Func<PlayerCharacter, Vector3> RespawnPositionProvider;
        /// <summary>Server hook: raised on death before stats reset (inventory drops into a corpse, etc.).</summary>
        public static event Action<PlayerCharacter, string> ServerPlayerDied;
        /// <summary>Server hook: raised after a player respawned.</summary>
        public static event Action<PlayerCharacter> ServerPlayerRespawned;
        /// <summary>Server hook: raised before the player object despawns (disconnect) – used for saving.</summary>
        public static event Action<PlayerCharacter> ServerPlayerDespawning;

        public override void OnNetworkSpawn()
        {
            _input.enabled = IsOwner;
            if (!_all.Contains(this)) _all.Add(this);
            if (IsServer)
            {
                PlayerId = PlayerIdentityRegistry.GetPlayerId(OwnerClientId);
                _displayName.Value = new FixedString64Bytes(PlayerIdentityRegistry.GetPlayerName(OwnerClientId));
                _stats.ServerDied += OnServerDied;
            }
            _stats.Changed += OnStatsChanged;

            var streamer = Services.Get<WorldStreamer>();
            if (IsOwner)
            {
                Local = this;
                if (streamer != null) streamer.RegisterFocus(transform, true);
                UiFocus.Reset();
                GameEvents.RaiseLocalPlayerSpawned(gameObject);
            }
            else if (IsServer && streamer != null)
            {
                streamer.RegisterFocus(transform, false);
            }
            gameObject.name = $"Player_{OwnerClientId}{(IsOwner ? "_Local" : "")}";
        }

        public override void OnNetworkDespawn()
        {
            _all.Remove(this);
            if (IsServer)
            {
                ServerPlayerDespawning?.Invoke(this);
                _stats.ServerDied -= OnServerDied;
            }
            _stats.Changed -= OnStatsChanged;
            var streamer = Services.Get<WorldStreamer>();
            if (streamer != null) streamer.UnregisterFocus(transform);
            if (IsOwner)
            {
                if (Local == this) Local = null;
                GameEvents.RaiseLocalPlayerDespawned();
            }
        }

        private bool _wasDead;
        private void OnStatsChanged()
        {
            bool dead = _stats.IsDead;
            if (dead == _wasDead) return;
            _wasDead = dead;
            if (_bodyVisual != null) _bodyVisual.SetActive(!dead);
            if (IsOwner && dead) GameEvents.RaiseLocalPlayerDied(_stats.LastDamageCause);
        }

        private void OnServerDied(string cause)
        {
            ServerPlayerDied?.Invoke(this, cause);
            DiedClientRpc(cause);
        }

        [Rpc(SendTo.Owner)]
        private void DiedClientRpc(string cause) => GameEvents.RaiseLocalPlayerDied(cause);

        /// <summary>Owner: request respawn from the death screen.</summary>
        public void RequestRespawn() => RespawnRpc();

        [Rpc(SendTo.Server)]
        private void RespawnRpc()
        {
            if (!_stats.IsDead) return;
            _stats.ServerResetToDefaults();
            Vector3 pos = RespawnPositionProvider != null ? RespawnPositionProvider(this) : transform.position + Vector3.up;
            _motor.ServerTeleport(pos);
            ServerPlayerRespawned?.Invoke(this);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _all.Clear();
            Local = null; RespawnPositionProvider = null;ServerPlayerDied = null; ServerPlayerRespawned = null; ServerPlayerDespawning = null;
        }
    }
}
