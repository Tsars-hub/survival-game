using System;
using DeadAlive.Core;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Server-owned world clock replicated to clients. Drives sun/moon, ambient light and fog,
    /// and provides ambient temperature (biome + altitude + day/night curve) to gameplay.
    /// </summary>
    public class TimeOfDayManager : NetworkBehaviour, EnvironmentQuery.IProvider, ISaveable
    {
        [Header("References")]
        [SerializeField] private Light _sun;
        [SerializeField] private Light _moon;

        [Header("Lighting")]
        [SerializeField] private Gradient _sunColor;
        [SerializeField] private AnimationCurve _sunIntensity = AnimationCurve.EaseInOut(0f, 0f, 1f, 1.3f);
        [SerializeField] private float _moonIntensity = 0.06f;
        [SerializeField] private Gradient _ambientColor;
        [SerializeField] private Gradient _fogColor;
        [SerializeField] private float _dayFogDensity = 0.0012f;
        [SerializeField] private float _nightFogDensity = 0.0035f;

        [Header("Temperature")]
        [Tooltip("Half of the day/night temperature swing (°C).")]
        [SerializeField] private float _dailyAmplitude = 6f;
        [Tooltip("Hour of the warmest temperature.")]
        [SerializeField] private float _peakHour = 15f;

        [Header("Sync")]
        [Tooltip("Seconds between authoritative time corrections sent to clients.")]
        [SerializeField] private float _syncInterval = 5f;

        private readonly NetworkVariable<double> _syncedHours = new NetworkVariable<double>();
        private readonly NetworkVariable<float> _dayLengthMinutes = new NetworkVariable<float>(60f);
        private double _hours;
        private float _syncTimer;
        private WorldGenerator _gen;

        public double WorldTimeHours => _hours;
        public float HourOfDay => (float)(_hours % 24.0);
        public int Day => (int)(_hours / 24.0) + 1;
        public float GameHoursPerSecond => 24f / Mathf.Max(1f, _dayLengthMinutes.Value * 60f);
        public float Daylight { get; private set; } = 1f;
        public string SaveId => "time";

        public static TimeOfDayManager Instance { get; private set; }

        private void Awake()
        {
            Instance = this;
            if (_sunColor == null || _sunColor.colorKeys.Length < 2) _sunColor = MakeGradient(new Color(1f, 0.55f, 0.35f), new Color(1f, 0.96f, 0.88f));
            if (_ambientColor == null || _ambientColor.colorKeys.Length < 2) _ambientColor = MakeGradient(new Color(0.015f, 0.02f, 0.035f), new Color(0.42f, 0.45f, 0.5f));
            if (_fogColor == null || _fogColor.colorKeys.Length < 2) _fogColor = MakeGradient(new Color(0.02f, 0.025f, 0.035f), new Color(0.62f, 0.66f, 0.7f));
        }

        private static Gradient MakeGradient(Color night, Color day)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(night, 0f), new GradientColorKey(Color.Lerp(night, day, 0.6f), 0.5f), new GradientColorKey(day, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return g;
        }

        public override void OnNetworkSpawn()
        {
            _gen = Services.Get<WorldGenerator>();
            var lighting = Services.Get<WorldLighting>();
            if (lighting != null)
            {
                if (_sun == null) _sun = lighting.Sun;
                if (_moon == null) _moon = lighting.Moon;
            }
            EnvironmentQuery.SetProvider(this);
            if (IsServer)
            {
                _dayLengthMinutes.Value = GameSession.Settings.dayLengthMinutes;
                if (_hours <= 0.0) _hours = GameSession.Settings.startHour;
                _syncedHours.Value = _hours;
                SaveRegistry.Register(this);
            }
            else
            {
                _hours = _syncedHours.Value;
                _syncedHours.OnValueChanged += OnSynced;
            }
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            if (_sun != null) RenderSettings.sun = _sun;
            ApplyLighting();
        }

        public override void OnNetworkDespawn()
        {
            EnvironmentQuery.ClearProvider(this);
            _syncedHours.OnValueChanged -= OnSynced;
            SaveRegistry.Unregister(this);
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        private void OnSynced(double prev, double value)
        {
            // Snap only on large drift; otherwise smoothly converge.
            if (Math.Abs(value - _hours) > 0.25) _hours = value;
            else _hours = (_hours + value) * 0.5;
        }

        private void Update()
        {
            if (!IsSpawned) return;
            _hours += Time.deltaTime * GameHoursPerSecond;
            if (IsServer)
            {
                _syncTimer += Time.deltaTime;
                if (_syncTimer >= _syncInterval) { _syncTimer = 0f; _syncedHours.Value = _hours; }
            }
            ApplyLighting();
        }

        /// <summary>Server: jump the clock (admin/debug).</summary>
        public void ServerSetHour(float hour)
        {
            if (!IsServer) return;
            _hours = Math.Floor(_hours / 24.0) * 24.0 + Mathf.Repeat(hour, 24f);
            _syncedHours.Value = _hours;
        }

        private void ApplyLighting()
        {
            float h = HourOfDay;
            float sunDot = Mathf.Sin((h - 6f) / 12f * Mathf.PI); // -1 midnight, 1 noon
            Daylight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.12f, 0.35f, sunDot));
            float t = Mathf.Clamp01(Daylight);

            if (_sun != null)
            {
                _sun.transform.rotation = Quaternion.Euler((h / 24f) * 360f - 90f, 170f, 0f);
                _sun.intensity = _sunIntensity.Evaluate(Mathf.Clamp01(sunDot)) * t;
                _sun.color = _sunColor.Evaluate(t);
                _sun.enabled = _sun.intensity > 0.001f;
            }
            if (_moon != null)
            {
                _moon.transform.rotation = Quaternion.Euler((h / 24f) * 360f + 90f, 170f, 0f);
                _moon.intensity = _moonIntensity * (1f - t);
                _moon.enabled = _moon.intensity > 0.001f;
            }
            RenderSettings.ambientLight = _ambientColor.Evaluate(t);
            RenderSettings.fogColor = _fogColor.Evaluate(t);
            RenderSettings.fogDensity = Mathf.Lerp(_nightFogDensity, _dayFogDensity, t);
        }

        public float AmbientTemperatureAt(Vector3 position)
        {
            float baseC = _gen != null && _gen.IsInitialized ? _gen.BaseTemperatureAt(position) : 15f;
            float phase = (HourOfDay - _peakHour) / 24f * Mathf.PI * 2f;
            return baseC + Mathf.Cos(phase) * _dailyAmplitude - (1f - Daylight) * 1.5f;
        }

        [Serializable] private class Save { public double hours; }
        public string CaptureState() => JsonUtility.ToJson(new Save { hours = _hours });
        public void RestoreState(string json)
        {
            var s = JsonUtility.FromJson<Save>(json);
            if (s == null) return;
            _hours = s.hours;
            if (IsServer && IsSpawned) _syncedHours.Value = _hours;
        }
    }
}
