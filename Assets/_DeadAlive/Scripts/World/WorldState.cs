using DeadAlive.Core;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Network systems object that replicates the world seed and the hash of the server's <see cref="WorldLayout"/>.
    /// The server loads or generates the layout (<see cref="WorldLayoutService"/>); clients use their cached copy or
    /// download it (<see cref="WorldLayoutSync"/>). Every peer then builds terrain/meshes locally from the layout.
    /// </summary>
    public class WorldState : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private WorldGenerator _generator;

        [Header("Water")]
        [Tooltip("Extra size of the sea plane beyond the world edges (m).")]
        [SerializeField] private float _waterMargin = 3000f;

        private readonly NetworkVariable<int> _seed = new NetworkVariable<int>();
        private readonly NetworkVariable<int> _worldSize = new NetworkVariable<int>(8192);
        private readonly NetworkVariable<bool> _configured = new NetworkVariable<bool>();
        private readonly NetworkVariable<ulong> _layoutHash = new NetworkVariable<ulong>();
        private readonly NetworkVariable<int> _layoutSize = new NetworkVariable<int>();
        private bool _initialized;
        private WorldLayoutService _service;
        private readonly WorldLayoutSync _sync = new WorldLayoutSync();
        private float _nextProgress;

        public static WorldState Instance { get; private set; }
        public int Seed => _seed.Value;
        public bool IsWorldInitialized => _initialized;
        public ulong LayoutHash => _layoutHash.Value;
        /// <summary>Server: true when the layout was generated now for a world that already had a save (old saves).</summary>
        public bool LayoutRegeneratedForExistingWorld => _service != null && _service.GeneratedForExistingWorld;

        private void Awake() => Instance = this;

        /// <summary>Server: set the world parameters (call before or right after spawning).</summary>
        public void ServerConfigure(int seed, int worldSize)
        {
            _seed.Value = seed;
            _worldSize.Value = worldSize;
            _configured.Value = true;
        }

        public override void OnNetworkSpawn()
        {
            if (_generator == null) _generator = Services.Get<WorldGenerator>();
            if (_generator == null) { Debug.LogError("[WorldState] No WorldGenerator found in the scene."); return; }
            _sync.Register(NetworkManager, IsServer, () => _service != null && _service.IsReady ? (_service.Bytes, _service.Hash) : (null, 0UL));
            if (IsServer)
            {
                if (!_configured.Value) ServerConfigure(GameSession.Settings.worldSeed, GameSession.Settings.worldSizeMeters);
                _service = new WorldLayoutService();
                _service.Start(_generator, _seed.Value, _worldSize.Value, GameSession.Settings.worldName, true);
            }
            else
            {
                _sync.ClientCompleted += OnLayoutDownloaded;
                _layoutHash.OnValueChanged += OnLayoutHashChanged;
                if (_layoutHash.Value != 0) OnLayoutHashChanged(0, _layoutHash.Value);
            }
        }

        public override void OnNetworkDespawn()
        {
            _sync.Unregister();
            _sync.ClientCompleted -= OnLayoutDownloaded;
            _layoutHash.OnValueChanged -= OnLayoutHashChanged;
        }

        private void Update()
        {
            if (!IsSpawned) return;
            if (IsServer)
            {
                if (!_initialized && _service != null)
                {
                    if (_service.Poll())
                    {
                        _layoutHash.Value = _service.Hash;
                        _layoutSize.Value = _service.Bytes.Length;
                        InitializeWorld(_service.Layout);
                    }
                    else ReportProgress(_service.Stage, _service.Progress, false);
                }
                _sync.ServerPump();
            }
            else
            {
                _sync.ClientPump();
                if (!_initialized && _sync.ClientBusy) ReportProgress("Downloading world layout", _sync.ClientProgress, true);
            }
        }

        private void ReportProgress(string stage, float p, bool download)
        {
            if (Time.unscaledTime < _nextProgress) return;
            _nextProgress = Time.unscaledTime + 0.2f;
            GameEvents.RaiseLayoutProgress(stage, p, download);
        }

        private void OnLayoutHashChanged(ulong previous, ulong hash)
        {
            if (_initialized || hash == 0) return;
            var cached = LayoutCache.TryLoad(hash);
            if (cached != null) { Debug.Log($"[WorldState] Using cached layout {World.LayoutHash.ToHex(hash)}."); InitializeWorld(cached); }
            else _sync.ClientRequest(hash);
        }

        private void OnLayoutDownloaded(WorldLayout layout, byte[] bytes) => InitializeWorld(layout);

        private void InitializeWorld(WorldLayout layout)
        {
            if (_initialized) return;
            _initialized = true;
            _generator.Initialize(layout);
            CreateWater();
            GameEvents.RaiseLayoutProgress("Ready", 1f, false);
            GameEvents.RaiseWorldReady();
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        private void CreateWater()
        {
            var water = GameObject.CreatePrimitive(PrimitiveType.Plane);
            water.name = "Sea";
            Destroy(water.GetComponent<Collider>());
            float size = (_worldSize.Value + _waterMargin * 2f) / 10f;
            water.transform.SetParent(transform, false);
            water.transform.position = new Vector3(0f, _generator.SeaLevel, 0f);
            water.transform.localScale = new Vector3(size, 1f, size);
            var mat = _generator.Settings.waterMaterial;
            var r = water.GetComponent<MeshRenderer>();
            if (mat != null) r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }
}
