using System;
using UnityEngine;

namespace DeadAlive.Core
{
    /// <summary>
    /// Local (per-machine) player settings stored in PlayerPrefs. Video/audio are applied immediately;
    /// gameplay systems read the values and listen to <see cref="Changed"/>.
    /// </summary>
    public static class GameSettings
    {
        public const float DefaultSensitivity = 1f, DefaultFov = 70f, DefaultVolume = 0.8f;

        private const string K = "DeadAlive.Settings.";

        public static float MouseSensitivity { get => PlayerPrefs.GetFloat(K + "Sensitivity", DefaultSensitivity); set => PlayerPrefs.SetFloat(K + "Sensitivity", Mathf.Clamp(value, 0.1f, 3f)); }
        public static bool InvertY { get => PlayerPrefs.GetInt(K + "InvertY", 0) == 1; set => PlayerPrefs.SetInt(K + "InvertY", value ? 1 : 0); }
        public static float FieldOfView { get => PlayerPrefs.GetFloat(K + "Fov", DefaultFov); set => PlayerPrefs.SetFloat(K + "Fov", Mathf.Clamp(value, 55f, 100f)); }
        public static float MasterVolume { get => PlayerPrefs.GetFloat(K + "Volume", DefaultVolume); set => PlayerPrefs.SetFloat(K + "Volume", Mathf.Clamp01(value)); }
        public static int QualityLevel { get => Mathf.Clamp(PlayerPrefs.GetInt(K + "Quality", QualitySettings.GetQualityLevel()), 0, QualitySettings.names.Length - 1); set => PlayerPrefs.SetInt(K + "Quality", value); }
        public static FullScreenMode DisplayMode { get => (FullScreenMode)PlayerPrefs.GetInt(K + "DisplayMode", (int)FullScreenMode.FullScreenWindow); set => PlayerPrefs.SetInt(K + "DisplayMode", (int)value); }
        /// <summary>Resolution as "WIDTHxHEIGHT" (empty = current/native).</summary>
        public static string Resolution { get => PlayerPrefs.GetString(K + "Resolution", string.Empty); set => PlayerPrefs.SetString(K + "Resolution", value ?? string.Empty); }
        public static bool VSync { get => PlayerPrefs.GetInt(K + "VSync", 1) == 1; set => PlayerPrefs.SetInt(K + "VSync", value ? 1 : 0); }

        /// <summary>Raised after <see cref="Apply"/>.</summary>
        public static event Action Changed;

        /// <summary>Applies video/audio settings, saves PlayerPrefs and notifies listeners.</summary>
        public static void Apply()
        {
            if (QualitySettings.GetQualityLevel() != QualityLevel) QualitySettings.SetQualityLevel(QualityLevel, true);
            QualitySettings.vSyncCount = VSync ? 1 : 0;
            AudioListener.volume = MasterVolume;
            if (!Application.isEditor)
            {
                if (TryParseResolution(Resolution, out int w, out int h)) Screen.SetResolution(w, h, DisplayMode);
                else Screen.fullScreenMode = DisplayMode;
            }
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        public static void ResetToDefaults()
        {
            foreach (var key in new[] { "Sensitivity", "InvertY", "Fov", "Volume", "Quality", "DisplayMode", "Resolution", "VSync" })
                PlayerPrefs.DeleteKey(K + key);
            Apply();
        }

        public static bool TryParseResolution(string s, out int w, out int h)
        {
            w = h = 0;
            if (string.IsNullOrEmpty(s)) return false;
            var parts = s.Split('x');
            return parts.Length == 2 && int.TryParse(parts[0], out w) && int.TryParse(parts[1], out h) && w > 0 && h > 0;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Changed = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplyOnStartup()
        {
            if (Application.isBatchMode) return; // dedicated server: no video/audio
            Apply();
        }
    }

    public enum WorldDifficulty { Relaxed, Survivor, Hardcore }

    public static class WorldDifficultyExtensions
    {
        /// <summary>Applies a difficulty preset to new-world settings.</summary>
        public static void ApplyTo(this WorldDifficulty d, ServerSettings.Data s)
        {
            switch (d)
            {
                case WorldDifficulty.Relaxed:
                    s.zombieDensityMultiplier = 0.5f; s.survivalDrainMultiplier = 0.6f; s.lootMultiplier = 1.5f; break;
                case WorldDifficulty.Survivor:
                    s.zombieDensityMultiplier = 1f; s.survivalDrainMultiplier = 1f; s.lootMultiplier = 1f; break;
                case WorldDifficulty.Hardcore:
                    s.zombieDensityMultiplier = 1.8f; s.survivalDrainMultiplier = 1.4f; s.lootMultiplier = 0.6f; break;
            }
        }

        public static string Describe(this WorldDifficulty d) => d switch
        {
            WorldDifficulty.Relaxed => "Fewer infected, slower hunger and thirst, more loot.",
            WorldDifficulty.Survivor => "The intended experience.",
            WorldDifficulty.Hardcore => "Large hordes, harsh survival needs, scarce loot.",
            _ => string.Empty
        };
    }
}
