using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Player;
using DeadAlive.World;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Networking
{
    /// <summary>
    /// Server: spawns a player object for each client once it has loaded the world scene,
    /// restoring saved state or creating a fresh character with a starter kit.
    /// </summary>
    public class PlayerSpawnManager : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private NetworkObject _playerPrefab;
        [SerializeField] private WorldGenerator _generator;

        private readonly HashSet<ulong> _readyClients = new HashSet<ulong>();
        private NetworkManager _nm;

        private void Start()
        {
            _nm = NetworkManager.Singleton;
            if (_nm == null || !_nm.IsServer) return;
            _nm.SceneManager.OnSceneEvent += OnSceneEvent;
            _nm.OnClientDisconnectCallback += OnClientDisconnected;
            PlayerCharacter.RespawnPositionProvider = p => _generator.FindSpawnPoint((uint)Random.Range(1, int.MaxValue));
            PlayerCharacter.ServerPlayerRespawned += OnRespawned;
            if (_nm.IsHost) _readyClients.Add(NetworkManager.ServerClientId);
        }

        private void OnDestroy()
        {
            PlayerCharacter.ServerPlayerRespawned -= OnRespawned;
            if (_nm == null) return;
            if (_nm.SceneManager != null) _nm.SceneManager.OnSceneEvent -= OnSceneEvent;
            _nm.OnClientDisconnectCallback -= OnClientDisconnected;
        }

        private void OnSceneEvent(SceneEvent e)
        {
            if (e.SceneEventType == SceneEventType.LoadComplete || e.SceneEventType == SceneEventType.SynchronizeComplete)
                _readyClients.Add(e.ClientId);
        }

        private void OnClientDisconnected(ulong id) => _readyClients.Remove(id);

        private void Update()
        {
            if (_nm == null || !_nm.IsServer || !_generator.IsInitialized) return;
            if (SaveManager.Instance != null && !SaveManager.Instance.IsWorldRestored) return;
            foreach (var id in _readyClients)
            {
                if (!_nm.ConnectedClients.TryGetValue(id, out var client) || client.PlayerObject != null) continue;
                Spawn(id);
                break; // one per frame
            }
        }

        private void Spawn(ulong clientId)
        {
            string playerId = PlayerIdentityRegistry.GetPlayerId(clientId);
            bool hasSave = SaveManager.TryLoadPlayer(playerId, out var data) && !data.dead;
            Vector3 pos = hasSave ? data.position + Vector3.up * 0.5f : _generator.FindSpawnPoint(StableHash.Fnv1a(playerId));
            if (hasSave && !IsValidRestoredPosition(playerId, data.position))
            {
                pos = _generator.FindSpawnPoint(StableHash.Fnv1a(playerId));
                Debug.LogWarning($"[PlayerSpawnManager] Saved position of {playerId} is invalid for the current world layout; moved to {pos}.");
            }
            Quaternion rot = Quaternion.Euler(0f, hasSave ? data.yaw : Random.Range(0f, 360f), 0f);

            var no = Instantiate(_playerPrefab, pos, rot);
            no.SpawnAsPlayerObject(clientId, true);

            var stats = no.GetComponent<Gameplay.Survival.SurvivalStats>();
            var inv = no.GetComponent<PlayerInventory>();
            if (hasSave)
            {
                stats.RestoreState(data.survival);
                inv.RestoreState(data.inventory);
            }
            else inv.ServerGiveStarterKit();
            _spawnedThisSession.Add(playerId);
            Debug.Log($"[PlayerSpawnManager] Spawned {PlayerIdentityRegistry.GetPlayerName(clientId)} at {pos} ({(hasSave ? "restored" : "new character")}).");
        }

        private readonly HashSet<string> _spawnedThisSession = new HashSet<string>();

        /// <summary>Old saves (layout regenerated) or positions underwater / far from the ground are not trusted.</summary>
        private bool IsValidRestoredPosition(string playerId, Vector3 p)
        {
            bool firstSpawn = _spawnedThisSession.Add(playerId);
            if (firstSpawn && DeadAlive.World.WorldState.Instance != null && DeadAlive.World.WorldState.Instance.LayoutRegeneratedForExistingWorld) return false;
            float ground = _generator.HeightAt(p);
            if (_generator.IsUnderwater(p) && p.y < _generator.WaterLevelAt(p.x, p.z)) return false;
            // Inside buildings the player can be above the terrain (upper floors) but never far below it.
            return p.y > ground - 2f && p.y < ground + 40f;
        }

        private void OnRespawned(PlayerCharacter p)
        {
            var inv = p.GetComponent<PlayerInventory>();
            if (inv != null) inv.ServerGiveStarterKit();
        }
    }
}
