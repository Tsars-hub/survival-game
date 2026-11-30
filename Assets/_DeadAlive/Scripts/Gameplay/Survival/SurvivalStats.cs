using System;
using DeadAlive.Core;
using DeadAlive.World;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    [Serializable]
    public class SurvivalSaveData
    {
        public float[] stats;
        public int wounds;
    }

    /// <summary>
    /// Server-authoritative survival simulation (health, stamina, hunger, thirst, body temp, fatigue, blood).
    /// Values replicate via NetworkVariables; status flags drive HUD icons.
    /// </summary>
    public class SurvivalStats : NetworkBehaviour, IDamageable
    {
        public const int StatCount = 7;

        [Header("Config")]
        [SerializeField] private SurvivalConfig _config;
        [SerializeField] private StatusEffect[] _effects;

        [Header("Simulation")]
        [Tooltip("Server survival ticks per second.")]
        [SerializeField] private float _tickRate = 4f;

        // NGO only discovers NetworkVariables declared as fields, so each stat gets its own field (order = StatType).
        private readonly NetworkVariable<float> _health = new NetworkVariable<float>();
        private readonly NetworkVariable<float> _stamina = new NetworkVariable<float>();
        private readonly NetworkVariable<float> _hunger = new NetworkVariable<float>();
        private readonly NetworkVariable<float> _thirst = new NetworkVariable<float>();
        private readonly NetworkVariable<float> _bodyTemp = new NetworkVariable<float>();
        private readonly NetworkVariable<float> _fatigue = new NetworkVariable<float>();
        private readonly NetworkVariable<float> _blood = new NetworkVariable<float>();
        private NetworkVariable<float>[] _values;
        private readonly NetworkVariable<int> _flags= new NetworkVariable<int>();
        private readonly NetworkVariable<int> _wounds = new NetworkVariable<int>();
        private readonly NetworkVariable<float> _maxStaminaMul = new NetworkVariable<float>(1f);
        private readonly NetworkVariable<float> _moveSpeedMul = new NetworkVariable<float>(1f);
        private readonly NetworkVariable<bool> _isDead = new NetworkVariable<bool>();

        private readonly SurvivalContext _ctx = new SurvivalContext();
        private float _tickTimer;
        private float _lastStaminaUse;
        private Vector3 _lastServerPos;
        private float _measuredSpeed;

        public SurvivalConfig Config => _config;
        public StatusFlags Flags => (StatusFlags)_flags.Value;
        public int Wounds => _wounds.Value;
        public float MaxStaminaMul => _maxStaminaMul.Value;
        public float MoveSpeedMul => _moveSpeedMul.Value;
        public bool IsDead => _isDead.Value;
        public bool IsAlive => !_isDead.Value;
        public float CarryWeightKg { get; private set; }
        public float CarryCapacityKg { get; private set; }
        public bool IsSleeping { get; private set; }
        public string LastDamageCause { get; private set; } = "Unknown";

        /// <summary>Server: raised once when health reaches zero. Arg: cause.</summary>
        public event Action<string> ServerDied;
        /// <summary>All peers: raised when any replicated value changes.</summary>
        public event Action Changed;

        /// <summary>Server: set by the motor each frame (owner-reported intent, validated by measured speed).</summary>
        public bool ActivitySprinting { get; set; }

        private void Awake()
        {
            _values = new[] { _health, _stamina, _hunger, _thirst, _bodyTemp, _fatigue, _blood };
            CarryCapacityKg= _config != null ? _config.baseCarryCapacityKg : 25f;
        }

        public override void OnNetworkSpawn()
        {
            for (int i = 0; i < StatCount; i++) _values[i].OnValueChanged += OnAnyChanged;
            _flags.OnValueChanged += OnIntChanged;
            _wounds.OnValueChanged += OnIntChanged;
            _isDead.OnValueChanged += OnBoolChanged;
            if (IsServer)
            {
                ServerResetToDefaults();
                _lastServerPos = transform.position;
            }
        }

        public override void OnNetworkDespawn()
        {
            for (int i = 0; i < StatCount; i++) _values[i].OnValueChanged -= OnAnyChanged;
            _flags.OnValueChanged -= OnIntChanged;
            _wounds.OnValueChanged -= OnIntChanged;
            _isDead.OnValueChanged -= OnBoolChanged;
        }

        private void OnAnyChanged(float a, float b) => Changed?.Invoke();
        private void OnIntChanged(int a, int b) => Changed?.Invoke();
        private void OnBoolChanged(bool a, bool b) => Changed?.Invoke();

        public float Get(StatType t) => _values[(int)t].Value;
        public float Max(StatType t)
        {
            var d = _config.Get(t);
            float max = d != null ? d.max : 100f;
            return t == StatType.Stamina ? max * _maxStaminaMul.Value : max;
        }
        public float Normalized(StatType t)
        {
            var d = _config.Get(t);
            if (d == null) return 0f;
            return Mathf.InverseLerp(d.min, t == StatType.Stamina ? d.max * _maxStaminaMul.Value : d.max, Get(t));
        }
        public bool HasFlag(StatusFlags f) => (Flags & f) != 0;

        #region Server API
        public void ServerResetToDefaults()
        {
            if (!IsServer) return;
            foreach (StatType t in Enum.GetValues(typeof(StatType)))
            {
                var d = _config.Get(t);
                _values[(int)t].Value = d != null ? d.start : 100f;
            }
            _wounds.Value = 0;
            _flags.Value = 0;
            _isDead.Value = false;
            IsSleeping = false;
            LastDamageCause = "Unknown";
        }

        public void ServerModify(StatType t, float delta)
        {
            if (!IsServer || _isDead.Value || Mathf.Approximately(delta, 0f)) return;
            var d = _config.Get(t);
            float min = d != null ? d.min : 0f, max = d != null ? d.max : 100f;
            if (t == StatType.Stamina) max *= _maxStaminaMul.Value;
            _values[(int)t].Value = Mathf.Clamp(_values[(int)t].Value + delta, min, max);
            if (t == StatType.Stamina && delta < 0f) _lastStaminaUse = Time.time;
            if (t == StatType.Health && _values[(int)t].Value <= 0f) ServerDie(LastDamageCause);
        }

        public void ServerSet(StatType t, float value)
        {
            if (!IsServer) return;
            var d = _config.Get(t);
            _values[(int)t].Value = d != null ? Mathf.Clamp(value, d.min, d.max) : value;
        }

        /// <summary>Owner-side stamina cost request (jumps, swings) is applied by the server.</summary>
        public bool ServerTryUseStamina(float amount)
        {
            if (!IsServer || Get(StatType.Stamina) < amount * 0.5f) return false;
            ServerModify(StatType.Stamina, -amount);
            return true;
        }

        public void ServerAddWound()
        {
            if (!IsServer || _isDead.Value) return;
            _wounds.Value = Mathf.Min(_config.maxWounds, _wounds.Value + 1);
        }

        public bool ServerRemoveWound()
        {
            if (!IsServer || _wounds.Value <= 0) return false;
            _wounds.Value--;
            return true;
        }

        public void ServerSetCarry(float weightKg, float capacityKg)
        {
            CarryWeightKg = weightKg;
            CarryCapacityKg = capacityKg;
        }

        public void ServerSetSleeping(bool sleeping) => IsSleeping = sleeping;

        public void ApplyDamage(in DamageInfo info)
        {
            if (!IsServer || _isDead.Value) return;
            LastDamageCause = info.Type switch
            {
                DamageType.Bite => "Killed by the infected",
                DamageType.Fall => "Fell to death",
                DamageType.Bullet => "Shot",
                _ => "Killed"
            };
            if (info.BleedChance > 0f && UnityEngine.Random.value < info.BleedChance) ServerAddWound();
            IsSleeping = false;
            ServerModify(StatType.Health, -info.Amount);
        }

        private void ServerDie(string cause)
        {
            if (_isDead.Value) return;
            _isDead.Value = true;
            Debug.Log($"[SurvivalStats] {name} died: {cause}");
            ServerDied?.Invoke(cause);
        }

        public SurvivalSaveData CaptureState()
        {
            var s = new SurvivalSaveData { stats = new float[StatCount], wounds = _wounds.Value };
            for (int i = 0; i < StatCount; i++) s.stats[i] = _values[i].Value;
            return s;
        }

        public void RestoreState(SurvivalSaveData s)
        {
            if (!IsServer || s?.stats == null) return;
            for (int i = 0; i < StatCount && i < s.stats.Length; i++) _values[i].Value = s.stats[i];
            _wounds.Value = s.wounds;
            if (_values[(int)StatType.Health].Value <= 0f) _values[(int)StatType.Health].Value = 1f;
        }
        #endregion

        private void Update()
        {
            if (!IsServer || !IsSpawned || _isDead.Value) return;
            _tickTimer += Time.deltaTime;
            float interval = 1f / _tickRate;
            if (_tickTimer < interval) return;
            float dt = _tickTimer;
            _tickTimer = 0f;
            ServerTick(dt);
        }

        private void ServerTick(float dt)
        {
            Vector3 pos = transform.position;
            Vector3 delta = pos - _lastServerPos; delta.y = 0f;
            _measuredSpeed = delta.magnitude / Mathf.Max(dt, 0.0001f);
            _lastServerPos = pos;

            bool moving = _measuredSpeed > 0.5f;
            bool sprinting = ActivitySprinting && _measuredSpeed > 3.8f;
            float multiplier = GameSession.Settings.survivalDrainMultiplier;

            _ctx.Stats = this;
            _ctx.Config = _config;
            _ctx.DeltaSeconds = dt;
            _ctx.DeltaGameHours = dt * EnvironmentQuery.GameHoursPerSecond;
            _ctx.AmbientTemperature = EnvironmentQuery.AmbientTemperatureAt(pos);
            _ctx.CarryWeightKg = CarryWeightKg;
            _ctx.CarryCapacityKg = CarryCapacityKg;
            _ctx.Wounds = _wounds.Value;
            _ctx.IsSleeping = IsSleeping;
            _ctx.Flags = StatusFlags.None;
            _ctx.Modifiers = SurvivalModifiers.Default;
            _ctx.LastDamageCause = LastDamageCause;

            // Effects first: they produce modifiers used by the base simulation.
            if (_config.effects != null)
                foreach (var e in _config.effects)
                {
                    if (e == null || !e.IsActive(_ctx)) continue;
                    _ctx.Flags |= e.flag;
                    e.Tick(_ctx);
                    if (_isDead.Value) return;
                }
            LastDamageCause = _ctx.LastDamageCause;
            var mods = _ctx.Modifiers;

            float activity = sprinting ? _config.sprintActivityMultiplier : moving ? _config.moveActivityMultiplier : 1f;
            float hours = _ctx.DeltaGameHours * multiplier * mods.NeedsDrainMul;
            if (IsSleeping) hours = dt * EnvironmentQuery.GameHoursPerSecond * _config.sleepNeedsMultiplier * multiplier;

            // Hunger / thirst
            ServerModify(StatType.Hunger, Rate(StatType.Hunger) * hours * activity);
            ServerModify(StatType.Thirst, Rate(StatType.Thirst) * hours * activity);

            // Fatigue
            if (IsSleeping) ServerModify(StatType.Fatigue, -_config.sleepFatigueRecoveryPerSecond * dt);
            else ServerModify(StatType.Fatigue, Rate(StatType.Fatigue) * _ctx.DeltaGameHours * activity);

            // Stamina (real-time)
            if (sprinting) ServerModify(StatType.Stamina, -_config.sprintDrainPerSecond * mods.StaminaDrainMul * dt);
            else if (Time.time - _lastStaminaUse > _config.staminaRegenDelay)
                ServerModify(StatType.Stamina, _config.staminaRegenPerSecond * mods.StaminaRegenMul * (moving ? 0.6f : 1f) * dt);

            // Body temperature drifts toward an equilibrium driven by ambient temperature and activity.
            float insulation = 0f; // Milestone 3: clothing insulation/wetness.
            float target = _config.normalBodyTemp + (_ctx.AmbientTemperature + insulation - _config.comfortAmbient) * _config.ambientInfluence
                           + (sprinting ? 0.6f : moving ? 0.2f : 0f);
            target = Mathf.Clamp(target, 30f, 42f);
            float body = Get(StatType.BodyTemp);
            ServerSet(StatType.BodyTemp, Mathf.MoveTowards(body, target, _config.bodyTempChangePerHour * _ctx.DeltaGameHours));

            // Natural recovery
            bool fed = Get(StatType.Hunger) > 40f && Get(StatType.Thirst) > 40f;
            if (fed && _wounds.Value == 0) ServerModify(StatType.BloodVolume, _config.bloodRegenPerHour * _ctx.DeltaGameHours * (IsSleeping ? 3f : 1f));
            if (fed && _wounds.Value == 0 && Get(StatType.BloodVolume) > _config.bloodLossThreshold && (_ctx.Flags & (StatusFlags.Hypothermia)) == 0)
                ServerModify(StatType.Health, _config.healthRegenPerHour * _ctx.DeltaGameHours * (IsSleeping ? 4f : 1f));

            // Informational flags
            var flags = _ctx.Flags;
            if (Get(StatType.Hunger) < _config.hungryThreshold) flags |= StatusFlags.Hungry;
            if (Get(StatType.Thirst) < _config.thirstyThreshold) flags |= StatusFlags.Thirsty;
            if (Get(StatType.Fatigue) >= _config.tiredThreshold) flags |= StatusFlags.Tired;
            if (Get(StatType.BodyTemp) < _config.coldThreshold) flags |= StatusFlags.Cold;
            if (IsSleeping) flags |= StatusFlags.Sleeping;
            if (Get(StatType.Stamina) < 2f) flags |= StatusFlags.NoSprint;
            _flags.Value = (int)flags;

            if (!Mathf.Approximately(_maxStaminaMul.Value, mods.MaxStaminaMul)) _maxStaminaMul.Value = mods.MaxStaminaMul;
            if (!Mathf.Approximately(_moveSpeedMul.Value, mods.MoveSpeedMul)) _moveSpeedMul.Value = mods.MoveSpeedMul;
        }

        private float Rate(StatType t)
        {
            var d = _config.Get(t);
            return d != null ? d.baseRatePerGameHour : 0f;
        }
    }
}
