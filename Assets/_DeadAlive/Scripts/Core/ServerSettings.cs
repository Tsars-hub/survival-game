using System;
using System.IO;
using UnityEngine;

namespace DeadAlive.Core
{
    /// <summary>Server-admin configurable world rules. Values can be overridden by serverconfig.json and CLI args.</summary>
    [CreateAssetMenu(menuName = "Dead Alive/Server Settings", fileName = "ServerSettings")]
    public class ServerSettings : ScriptableObject
    {
        [Serializable]
        public class Data
        {
            [Header("World")]
            [Tooltip("World generation seed.")] public int worldSeed = 1337;
            [Tooltip("World name used for the save folder.")] public string worldName = "World1";
            [Tooltip("World edge length in meters (centered at origin).")] public int worldSizeMeters = 8192;
            [Tooltip("Real-time minutes per in-game day.")] public float dayLengthMinutes = 60f;
            [Tooltip("In-game hour at which a new world starts.")] public float startHour = 8f;

            [Header("Difficulty")]
            public float zombieDensityMultiplier = 1f;
            public float lootMultiplier = 1f;
            public float survivalDrainMultiplier = 1f;
            public float corpseDespawnSeconds = 600f;

            [Header("Loot")]
            public bool lootRespawn = false;
            public float lootRespawnHours = 72f;

            [Header("Server")]
            public bool pvp = false;
            public int maxPlayers = 8;
            public ushort port = 7777;
            public float autosaveIntervalSeconds = 300f;
        }

        [SerializeField] private Data _data = new Data();
        public Data Values => _data;

        public const string ConfigFileName = "serverconfig.json";

        /// <summary>Creates a runtime copy, applying serverconfig.json (if present next to the save root) and CLI args.</summary>
        public Data CreateRuntimeCopy(bool applyConfigFile)
        {
            var copy = JsonUtility.FromJson<Data>(JsonUtility.ToJson(_data));
            if (applyConfigFile)
            {
                string path = Path.Combine(Application.persistentDataPath, ConfigFileName);
                if (File.Exists(path))
                {
                    try { JsonUtility.FromJsonOverwrite(File.ReadAllText(path), copy); }
                    catch (Exception e) { Debug.LogWarning($"[ServerSettings] Failed to parse {path}: {e.Message}"); }
                }
            }
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                switch (args[i])
                {
                    case "-seed": if (int.TryParse(args[i + 1], out var s)) copy.worldSeed = s; break;
                    case "-port": if (ushort.TryParse(args[i + 1], out var p)) copy.port = p; break;
                    case "-world": copy.worldName = args[i + 1]; break;
                }
            }
            return copy;
        }

        public static bool HasCommandLineFlag(string flag)
        {
            foreach (var a in Environment.GetCommandLineArgs()) if (a == flag) return true;
            return false;
        }
    }

    /// <summary>Holds the active runtime settings for the current session.</summary>
    public static class GameSession
    {
        public static ServerSettings.Data Settings { get; set; } = new ServerSettings.Data();
        public static bool IsDedicatedServer { get; set; }
        public static bool IsNewWorld { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { Settings = new ServerSettings.Data(); IsDedicatedServer = false; IsNewWorld = false; }
    }
}
