using DeadAlive.Core;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Server: spawns the networked world systems (WorldState, TimeOfDay, WorldObjectStates) from a prefab once the
    /// world scene is running. Avoids depending on in-scene placed NetworkObjects for core world bootstrapping.
    /// </summary>
    public class WorldSystemsSpawner : MonoBehaviour
    {
        [Header("Prefabs")]
        [Tooltip("Network prefab containing WorldState, TimeOfDayManager and WorldObjectStates.")]
        [SerializeField] private NetworkObject _systemsPrefab;

        private bool _spawned;

        private void Update()
        {
            if (_spawned) return;
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening || !nm.IsServer) return;
            _spawned = true;
            if (WorldState.Instance != null) return; // already present (e.g. restored or placed manually)
            var instance = Instantiate(_systemsPrefab);
            instance.Spawn(true); // WorldState configures seed/size from GameSession in OnNetworkSpawn (server)
            Debug.Log($"[WorldSystemsSpawner] Spawned world systems (seed {GameSession.Settings.worldSeed}).");
        }
    }
}
