using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Items;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Player
{
    /// <summary>
    /// Flashlight that works while a charged light-source item is on the hotbar ("clipped on").
    /// On/off state is server-owned; charge drains on the server.
    /// </summary>
    public class PlayerFlashlight : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private Light _light;
        [SerializeField] private PlayerInputHandler _input;
        [SerializeField] private PlayerInventory _inventory;

        [Header("Settings")]
        [Tooltip("Seconds between charge write-backs into the item (reduces sync traffic).")]
        [SerializeField] private float _drainInterval = 2f;
        [SerializeField] private float _lowChargeFlicker = 0.1f;

        private readonly NetworkVariable<bool> _on = new NetworkVariable<bool>();
        private readonly NetworkVariable<float> _chargeNormalized = new NetworkVariable<float>(1f);
        private float _drainTimer;
        private float _baseIntensity;

        public bool IsOn => _on.Value;

        private void Awake()
        {
            if (_light != null) { _baseIntensity = _light.intensity; _light.enabled = false; }
        }

        public override void OnNetworkSpawn()
        {
            _on.OnValueChanged += (_, v) => ApplyVisual();
            ApplyVisual();
            if (IsOwner) _input.FlashlightPressed += OnToggle;
        }

        public override void OnNetworkDespawn()
        {
            if (IsOwner && _input != null) _input.FlashlightPressed -= OnToggle;
        }

        private void OnToggle() => ToggleRpc();

        [Rpc(SendTo.Server)]
        private void ToggleRpc()
        {
            if (_on.Value) { _on.Value = false; return; }
            if (FindLight(out var item)) { _on.Value = true; _chargeNormalized.Value = item.charge / Mathf.Max(0.01f, item.Def.maxCharge); }
            else NoLightRpc();
        }

        [Rpc(SendTo.Owner)]
        private void NoLightRpc() => Debug.Log("[Flashlight] No charged flashlight on your hotbar.");

        private bool FindLight(out ItemInstance light)
        {
            foreach (var it in _inventory.HotbarItems())
            {
                var d = it.Def;
                if (d != null && d.HasTag(ItemTag.LightSource) && d.maxCharge > 0f && it.charge > 0f) { light = it; return true; }
            }
            light = ItemInstance.Empty;
            return false;
        }

        private void Update()
        {
            if (_light != null && _light.enabled)
            {
                float c = _chargeNormalized.Value;
                float flicker = c < _lowChargeFlicker && Random.value < 0.08f ? 0.2f : 1f;
                _light.intensity = _baseIntensity * Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(c * 3f)) * flicker;
            }
            if (!IsServer || !_on.Value) return;
            _drainTimer += Time.deltaTime;
            if (_drainTimer < _drainInterval) return;
            float dt = _drainTimer;
            _drainTimer = 0f;
            if (!FindLight(out var item)) { _on.Value = false; return; }
            item.charge = Mathf.Max(0f, item.charge - item.Def.chargeDrainPerSecond * dt);
            _inventory.ServerUpdateItem(item);
            _chargeNormalized.Value = item.charge / Mathf.Max(0.01f, item.Def.maxCharge);
            if (item.charge <= 0f) _on.Value = false;
        }

        private void ApplyVisual()
        {
            if (_light != null) _light.enabled = _on.Value;
        }
    }
}
