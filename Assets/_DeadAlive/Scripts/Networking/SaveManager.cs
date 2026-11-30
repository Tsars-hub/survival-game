using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using DeadAlive.Core;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Interaction;
using DeadAlive.Gameplay.Player;
using DeadAlive.Gameplay.Survival;
using DeadAlive.World;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Networking
{
    [Serializable]
    public class PlayerSaveData
    {
        public string playerId;
        public string playerName;
        public Vector3 position;
        public float yaw;
        public bool dead;
        public SurvivalSaveData survival;
        public PlayerInventorySave inventory;
    }

    [Serializable]
    public class WorldSaveFile
    {
        public string version;
        public int seed;
        public string savedAtUtc;
        public ServerSettings.Data settings;
        public List<string> keys = new List<string>();
        public List<string> values = new List<string>();

        [Serializable] private class TimeBlob { public double hours; }

        /// <summary>Lightweight info for the load menu.</summary>
        public struct Summary
        {
            public string worldName;
            public int seed;
            public DateTime savedAtLocal;
            public int day;
            public string difficulty;
            public int playerCount;
        }

        public static bool TryReadSummary(string worldName, out Summary summary)
        {
            summary = default;
            if (!TryRead(worldName, out var f)) return false;
            summary.worldName = worldName;
            summary.seed = f.seed;
            summary.savedAtLocal = DateTime.TryParse(f.savedAtUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var utc)
                ? DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime()
                : File.GetLastWriteTime(SaveSystemPaths.WorldFile(worldName));
            int ti = f.keys.IndexOf("time");
            double hours = 8;
            if (ti >= 0) { try { hours = JsonUtility.FromJson<TimeBlob>(f.values[ti]).hours; } catch { } }
            summary.day = (int)(hours / 24.0) + 1;
            float z = f.settings != null ? f.settings.zombieDensityMultiplier : 1f;
            summary.difficulty = z < 0.75f ? "Relaxed" : z > 1.4f ? "Hardcore" : "Survivor";
            string players = SaveSystemPaths.PlayersDir(worldName);
            summary.playerCount = Directory.Exists(players) ? Directory.GetFiles(players, "*.json").Length : 0;
            return true;
        }

        public static bool TryRead(string worldName, out WorldSaveFile file)
        {
            file = null;
            string path = SaveSystemPaths.WorldFile(worldName);
            if (!File.Exists(path)) return false;
            try { file = JsonUtility.FromJson<WorldSaveFile>(File.ReadAllText(path)); }
            catch (Exception e) { Debug.LogError($"[SaveManager] Failed to read {path}: {e.Message}"); }
            return file != null;
        }
    }

    /// <summary>
    /// Server-only persistence: world.json (seed, settings and every ISaveable system) and one file per player.
    /// Autosaves periodically and on shutdown.
    /// </summary>
    public class SaveManager : MonoBehaviour
    {
        private WorldSaveFile _loaded;
        private readonly HashSet<string> _restored = new HashSet<string>();
        private float _autosaveTimer;
        private bool _worldRestored;

        public static SaveManager Instance { get; private set; }
        public bool IsWorldRestored => _worldRestored;
        private static bool IsServer => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;

        private void Awake()
        {
            Instance = this;
            SaveRegistry.OnRegistered += OnLateRegistered;
            PlayerCharacter.ServerPlayerDespawning += SavePlayer;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            SaveRegistry.OnRegistered -= OnLateRegistered;
            PlayerCharacter.ServerPlayerDespawning -= SavePlayer;
        }

        private IEnumerator Start()
        {
            if (!IsServer) yield break;
            // Wait for networked world systems (in-scene NetworkObjects) to spawn.
            while (WorldState.Instance == null || !WorldState.Instance.IsSpawned) yield return null;
            while (WorldObjectStates.Instance == null || !WorldObjectStates.Instance.IsSpawned) yield return null;
            yield return null;

            string world = GameSession.Settings.worldName;
            if (!GameSession.IsNewWorld && WorldSaveFile.TryRead(world, out _loaded))
            {
                foreach (var s in new List<ISaveable>(SaveRegistry.All)) TryRestore(s);
                Debug.Log($"[SaveManager] Loaded world '{world}' (seed {_loaded.seed}, saved {_loaded.savedAtUtc}).");
            }
            else
            {
                Debug.Log($"[SaveManager] New world '{world}' (seed {GameSession.Settings.worldSeed}).");
                SaveWorld(); // create the folder/header immediately so "Continue" works
            }
            _worldRestored = true;
        }

        private void OnLateRegistered(ISaveable s)
        {
            if (_worldRestored) TryRestore(s);
        }

        private void TryRestore(ISaveable s)
        {
            if (_loaded == null || _restored.Contains(s.SaveId)) return;
            int i = _loaded.keys.IndexOf(s.SaveId);
            if (i < 0) return;
            try { s.RestoreState(_loaded.values[i]); }
            catch (Exception e) { Debug.LogError($"[SaveManager] Restore of '{s.SaveId}' failed: {e}"); }
            _restored.Add(s.SaveId);
        }

        private void Update()
        {
            if (!IsServer || !_worldRestored) return;
            _autosaveTimer += Time.unscaledDeltaTime;
            if (_autosaveTimer >= GameSession.Settings.autosaveIntervalSeconds)
            {
                _autosaveTimer = 0f;
                SaveAll();
            }
        }

        private void OnApplicationQuit()
        {
            if (IsServer && _worldRestored) SaveAll();
        }

        public void SaveAll()
        {
            if (!IsServer) return;
            SaveWorld();
            foreach (var p in PlayerCharacter.All) SavePlayer(p);
            Debug.Log("[SaveManager] Saved.");
        }

        public void SaveWorld()
        {
            var s = GameSession.Settings;
            var file = new WorldSaveFile
            {
                version = NetworkBootstrap.GameVersion,
                seed = s.worldSeed,
                savedAtUtc = DateTime.UtcNow.ToString("u"),
                settings = s
            };
            foreach (var saveable in SaveRegistry.All)
            {
                try { file.keys.Add(saveable.SaveId); file.values.Add(saveable.CaptureState()); }
                catch (Exception e) { Debug.LogError($"[SaveManager] Capture of '{saveable.SaveId}' failed: {e}"); }
            }
            WriteAtomic(SaveSystemPaths.WorldFile(s.worldName), JsonUtility.ToJson(file));
        }

        public void SavePlayer(PlayerCharacter p)
        {
            if (!IsServer || p == null || string.IsNullOrEmpty(p.PlayerId)) return;
            var inv = p.GetComponent<PlayerInventory>();
            var data = new PlayerSaveData
            {
                playerId = p.PlayerId,
                playerName = p.DisplayName,
                position = p.transform.position,
                yaw = p.transform.eulerAngles.y,
                dead = p.Stats.IsDead,
                survival = p.Stats.CaptureState(),
                inventory = inv != null ? inv.CaptureState() : null
            };
            string dir = SaveSystemPaths.PlayersDir(GameSession.Settings.worldName);
            WriteAtomic(Path.Combine(dir, SaveSystemPaths.Sanitize(p.PlayerId) + ".json"), JsonUtility.ToJson(data));
        }

        public static bool TryLoadPlayer(string playerId, out PlayerSaveData data)
        {
            data = null;
            string path = Path.Combine(SaveSystemPaths.PlayersDir(GameSession.Settings.worldName), SaveSystemPaths.Sanitize(playerId) + ".json");
            if (!File.Exists(path)) return false;
            try { data = JsonUtility.FromJson<PlayerSaveData>(File.ReadAllText(path)); }
            catch (Exception e) { Debug.LogError($"[SaveManager] Failed to read player save: {e.Message}"); }
            return data != null;
        }

        private static void WriteAtomic(string path, string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }
    }
}
