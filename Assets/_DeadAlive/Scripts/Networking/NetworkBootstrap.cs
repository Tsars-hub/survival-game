using System;
using System.Text;
using DeadAlive.Core;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadAlive.Networking
{
    public enum SessionMode { None, SinglePlayer, Host, Client, Dedicated }

    /// <summary>
    /// Lives on the NetworkManager in the Bootstrap scene. Starts sessions (single player = local host),
    /// performs connection approval and drives scene flow (MainMenu ⇄ World).
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class NetworkBootstrap : MonoBehaviour
    {
        public const string GameVersion = "0.1.0-m1";

        [Header("Scenes")]
        [SerializeField] private string _mainMenuScene = "MainMenu";
        [SerializeField] private string _worldScene = "World";

        [Header("Settings")]
        [Tooltip("Default server/world settings (overridable by serverconfig.json and CLI).")]
        [SerializeField] private ServerSettings _defaultSettings;

        private NetworkManager _nm;
        private UnityTransport _transport;

        public static NetworkBootstrap Instance { get; private set; }
        public SessionMode Mode { get; private set; }
        public ServerSettings DefaultSettings => _defaultSettings;
        /// <summary>Raised on clients when the connection failed or was lost. Arg: reason.</summary>
        public event Action<string> Disconnected;
        public string LastDisconnectReason { get; private set; }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            _nm = GetComponent<NetworkManager>();
            _transport = GetComponent<UnityTransport>();
            _nm.ConnectionApprovalCallback = ApprovalCheck;
            _nm.OnClientDisconnectCallback += OnClientDisconnect;
            _nm.OnClientConnectedCallback += OnClientConnected;
        }

        private void Start()
        {
            bool dedicated = Application.isBatchMode || ServerSettings.HasCommandLineFlag("-server");
#if UNITY_SERVER
            dedicated = true;
#endif
            if (dedicated) StartDedicated();
            else if (SceneManager.GetActiveScene().name != _mainMenuScene) SceneManager.LoadScene(_mainMenuScene);
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            if (_nm != null)
            {
                _nm.OnClientDisconnectCallback -= OnClientDisconnect;
                _nm.OnClientConnectedCallback -= OnClientConnected;
            }
        }

        #region Session start
        /// <summary>Single player: a host that only listens on loopback and accepts one player.</summary>
        public void StartSinglePlayer(string worldName, int seed, bool isNewWorld, WorldDifficulty difficulty = WorldDifficulty.Survivor)
        {
            var s = PrepareSettings(worldName, seed, isNewWorld, difficulty);
            s.maxPlayers = 1;
            _transport.SetConnectionData("127.0.0.1", s.port, "127.0.0.1");
            StartHostInternal(SessionMode.SinglePlayer);
        }

        public void StartHost(string worldName, int seed, bool isNewWorld, ushort port, WorldDifficulty difficulty = WorldDifficulty.Survivor)
        {
            var s = PrepareSettings(worldName, seed, isNewWorld, difficulty);
            s.port = port;
            _transport.SetConnectionData("0.0.0.0", port, "0.0.0.0");
            StartHostInternal(SessionMode.Host);
        }

        public void StartClient(string address, ushort port)
        {
            _transport.SetConnectionData(address, port);
            _nm.NetworkConfig.ConnectionData = BuildPayload();
            Mode = SessionMode.Client;
            if (!_nm.StartClient()) Fail("Failed to start client.");
        }

        public void StartDedicated()
        {
            GameSession.IsDedicatedServer = true;
            var s = _defaultSettings != null ? _defaultSettings.CreateRuntimeCopy(true) : new ServerSettings.Data();
            GameSession.Settings = s;
            GameSession.IsNewWorld = !SaveSystemPaths.WorldExists(s.worldName);
            if (!GameSession.IsNewWorld && WorldSaveFile.TryRead(s.worldName, out var save)) s.worldSeed = save.seed;
            _transport.SetConnectionData("0.0.0.0", s.port, "0.0.0.0");
            Mode = SessionMode.Dedicated;
            Debug.Log($"[NetworkBootstrap] Starting dedicated server '{s.worldName}' seed {s.worldSeed} port {s.port}.");
            if (!_nm.StartServer()) { Debug.LogError("[NetworkBootstrap] Failed to start server."); Application.Quit(1); return; }
            _nm.SceneManager.LoadScene(_worldScene, LoadSceneMode.Single);
        }

        private ServerSettings.Data PrepareSettings(string worldName, int seed, bool isNewWorld, WorldDifficulty difficulty)
        {
            var s = _defaultSettings != null ? _defaultSettings.CreateRuntimeCopy(false) : new ServerSettings.Data();
            if (!isNewWorld && WorldSaveFile.TryRead(worldName, out var save) && save.settings != null)
            {
                // Continuing: the saved seed and world rules are authoritative.
                s = save.settings;
                s.worldSeed = save.seed;
            }
            else if (isNewWorld)
            {
                s.worldSeed = seed;
                difficulty.ApplyTo(s);
            }
            s.worldName = worldName;
            GameSession.Settings = s;
            GameSession.IsNewWorld = isNewWorld;
            GameSession.IsDedicatedServer = false;
            return s;
        }

        private void StartHostInternal(SessionMode mode)
        {
            Mode = mode;
            _nm.NetworkConfig.ConnectionData = BuildPayload();
            if (!_nm.StartHost()) { Fail("Failed to start host (port in use?)."); return; }
            _nm.SceneManager.LoadScene(_worldScene, LoadSceneMode.Single);
        }

        private static byte[] BuildPayload()
        {
            var p = new ConnectionPayload
            {
                version = GameVersion,
                playerId = PlayerIdentityRegistry.LocalPlayerId,
                playerName = PlayerIdentityRegistry.LocalPlayerName
            };
            return Encoding.UTF8.GetBytes(JsonUtility.ToJson(p));
        }
        #endregion

        #region Approval & connections
        private void ApprovalCheck(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            response.CreatePlayerObject = false; // PlayerSpawnManager spawns after the world scene is loaded.
            ConnectionPayload payload = null;
            try { payload = JsonUtility.FromJson<ConnectionPayload>(Encoding.UTF8.GetString(request.Payload)); }
            catch { /* invalid payload */ }

            if (payload == null || payload.version != GameVersion)
            {
                response.Approved = false;
                response.Reason = $"Version mismatch (server {GameVersion}).";
                return;
            }
            bool isHostSelf = request.ClientNetworkId == NetworkManager.ServerClientId;
            int connected = _nm.ConnectedClientsIds.Count;
            if (!isHostSelf && connected >= GameSession.Settings.maxPlayers)
            {
                response.Approved = false;
                response.Reason = "Server is full.";
                return;
            }
            if (PlayerIdentityRegistry.IsPlayerIdConnected(payload.playerId))
            {
                response.Approved = false;
                response.Reason = "This player is already connected.";
                return;
            }
            PlayerIdentityRegistry.Set(request.ClientNetworkId, payload);
            response.Approved = true;
        }

        private void OnClientConnected(ulong clientId)
        {
            if (_nm.IsServer) Debug.Log($"[NetworkBootstrap] Client {clientId} ({PlayerIdentityRegistry.GetPlayerName(clientId)}) connected.");
        }

        private void OnClientDisconnect(ulong clientId)
        {
            if (_nm.IsServer)
            {
                if (clientId != NetworkManager.ServerClientId)
                {
                    Debug.Log($"[NetworkBootstrap] Client {clientId} disconnected.");
                    PlayerIdentityRegistry.Remove(clientId);
                }
                return;
            }
            // We are a client and lost the connection (or were rejected).
            Fail(string.IsNullOrEmpty(_nm.DisconnectReason) ? "Disconnected from server." : _nm.DisconnectReason);
        }
        #endregion

        /// <summary>Ends the session and returns to the main menu. Server saves are triggered by SaveManager before this.</summary>
        public void Shutdown()
        {
            if (_nm.IsListening) _nm.Shutdown();
            PlayerIdentityRegistry.Clear();
            Mode = SessionMode.None;
            UiFocus.Reset();
            SceneManager.LoadScene(_mainMenuScene);
        }

        private void Fail(string reason)
        {
            LastDisconnectReason = reason;
            Debug.LogWarning($"[NetworkBootstrap] {reason}");
            if (_nm.IsListening) _nm.Shutdown();
            PlayerIdentityRegistry.Clear();
            Mode = SessionMode.None;
            UiFocus.Reset();
            Disconnected?.Invoke(reason);
            if (SceneManager.GetActiveScene().name != _mainMenuScene) SceneManager.LoadScene(_mainMenuScene);
        }
    }
}
