using DeadAlive.Core;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Items;
using DeadAlive.Gameplay.Player;
using DeadAlive.Gameplay.Survival;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Combat
{
    /// <summary>
    /// Melee attacks with the held weapon (or fists). Owner requests a swing; the server validates cooldown and
    /// stamina, sphere-casts, applies damage, durability loss and noise.
    /// </summary>
    public class PlayerCombat : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private PlayerCharacter _player;
        [SerializeField] private PlayerInventory _inventory;
        [SerializeField] private Transform _weaponVisualRoot;

        [Header("Fists")]
        [SerializeField] private MeleeStats _fists = new MeleeStats
        {
            damage = 6f, reach = 1.3f, staminaCost = 6f, cooldown = 0.6f, damageType = DamageType.Blunt, noiseRadius = 4f
        };

        [Header("Hit detection")]
        [SerializeField] private float _hitRadius = 0.3f;
        [SerializeField] private LayerMask _hitMask = ~0;

        private float _localCooldown;
        private float _serverNextSwing;
        private GameObject _heldVisual;
        private ItemDefinition _heldVisualDef;

        /// <summary>Owner: raised when a swing is performed (for view-model animation).</summary>
        public event System.Action Swung;
        public float SwingCooldownNormalized { get; private set; }

        public override void OnNetworkSpawn()
        {
            if (IsOwner) _player.Input.AttackPressed += OnAttack;
            if (IsOwner) _player.Input.HotbarPressed += OnHotbar;
            if (IsOwner) _player.Input.DropPressed += OnDrop;
        }

        public override void OnNetworkDespawn()
        {
            if (!IsOwner || _player.Input == null) return;
            _player.Input.AttackPressed -= OnAttack;
            _player.Input.HotbarPressed -= OnHotbar;
            _player.Input.DropPressed -= OnDrop;
        }

        private void OnHotbar(int index) => _inventory.RequestSelectHotbar(index);
        private void OnDrop() => _inventory.RequestDropHeld();

        private MeleeStats CurrentStats(out bool isWeapon)
        {
            var def = _inventory.HeldDefinition;
            isWeapon = def != null && def.isMeleeWeapon;
            return isWeapon ? def.melee : _fists;
        }

        private void Update()
        {
            UpdateHeldVisual();
            if (!IsOwner) return;
            var stats = CurrentStats(out _);
            _localCooldown -= Time.deltaTime;
            SwingCooldownNormalized = Mathf.Clamp01(_localCooldown / Mathf.Max(0.01f, stats.cooldown));
        }

        private void OnAttack()
        {
            if (_player.Stats.IsDead || _localCooldown > 0f) return;
            var stats = CurrentStats(out _);
            if (_player.Stats.Get(StatType.Stamina) < stats.staminaCost * 0.5f) return;
            _localCooldown = stats.cooldown;
            var pivot = _player.Motor.CameraPivot;
            Swung?.Invoke();
            SwingRpc(pivot.forward);
        }

        [Rpc(SendTo.Server)]
        private void SwingRpc(Vector3 direction)
        {
            if (_player.Stats.IsDead || Time.time < _serverNextSwing) return;
            var stats = CurrentStats(out bool isWeapon);
            if (!_player.Stats.ServerTryUseStamina(stats.staminaCost)) return;
            _serverNextSwing = Time.time + stats.cooldown * 0.9f;

            // Validate the aim direction is roughly where the player faces (anti-cheat lite).
            direction = direction.sqrMagnitude > 0.5f ? direction.normalized : transform.forward;
            var flat = new Vector3(direction.x, 0f, direction.z);
            if (flat.sqrMagnitude > 0.01f && Vector3.Angle(flat, transform.forward) > 60f) direction = transform.forward;

            Vector3 origin = _player.Motor.CameraPivot.position;
            float staminaFactor = Mathf.Lerp(0.6f, 1f, _player.Stats.Normalized(StatType.Stamina));
            NoiseSystem.Emit(new NoiseEvent(origin, stats.noiseRadius, NoiseType.Melee, gameObject));

            int mask = _hitMask & ~LayerMask.GetMask("Player", "WorldItem");
            if (!Physics.SphereCast(origin, _hitRadius, direction, out var hit, stats.reach, mask, QueryTriggerInteraction.Ignore))
            {
                // Allow hitting other players only in PvP.
                if (!GameSession.Settings.pvp || !Physics.SphereCast(origin, _hitRadius, direction, out hit, stats.reach, LayerMask.GetMask("Player"), QueryTriggerInteraction.Ignore)) return;
            }
            var target = hit.collider.GetComponentInParent<IDamageable>();
            if (target == null || ReferenceEquals(target, _player.Stats) || !target.IsAlive) return;
            if (target is SurvivalStats && !GameSession.Settings.pvp) return;

            float conditionFactor = 1f;
            if (isWeapon)
            {
                var held = _inventory.GetHeldItem();
                var def = held.Def;
                if (def != null && def.maxCondition > 0f)
                {
                    conditionFactor = Mathf.Lerp(0.5f, 1f, held.condition / def.maxCondition);
                    held.condition = Mathf.Max(0f, held.condition - stats.durabilityLossPerHit);
                    if (held.condition <= 0f) { held.count = 0; BrokeRpc(def.displayName); }
                    _inventory.ServerUpdateItem(held);
                }
            }

            target.ApplyDamage(new DamageInfo
            {
                Amount = stats.damage * staminaFactor * conditionFactor,
                Type = stats.damageType,
                Point = hit.point,
                Direction = direction,
                Instigator = gameObject,
                BleedChance = stats.bleedChance
            });
            NoiseSystem.Emit(new NoiseEvent(hit.point, stats.noiseRadius * 1.5f, NoiseType.Impact, gameObject));
        }

        [Rpc(SendTo.Owner)]
        private void BrokeRpc(string itemName) => Debug.Log($"[Combat] Your {itemName} broke!");

        /// <summary>Simple held-item visual (world prefab attached to the camera pivot).</summary>
        private void UpdateHeldVisual()
        {
            if (_weaponVisualRoot == null) return;
            var def = _inventory.HeldDefinition;
            if (def == _heldVisualDef) return;
            _heldVisualDef = def;
            if (_heldVisual != null) Destroy(_heldVisual);
            if (def == null || def.worldPrefab == null) return;
            _heldVisual = Instantiate(def.worldPrefab, _weaponVisualRoot);
            _heldVisual.transform.localPosition = Vector3.zero;
            _heldVisual.transform.localRotation = Quaternion.Euler(-70f, 0f, 0f);
            foreach (var c in _heldVisual.GetComponentsInChildren<Collider>()) Destroy(c);
            foreach (var r in _heldVisual.GetComponentsInChildren<Rigidbody>()) Destroy(r);
            foreach (var rend in _heldVisual.GetComponentsInChildren<Renderer>()) rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}
