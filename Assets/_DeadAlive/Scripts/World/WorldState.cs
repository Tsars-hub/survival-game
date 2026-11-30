using DeadAlive.Core;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// In-scene NetworkObject that replicates the world seed. Every peer regenerates the identical world locally;
    /// only the seed and gameplay deltas cross the network.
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
        private bool _initialized;

        public static WorldState Instance { get; private set; }
        public int Seed => _seed.Value;
        public bool IsWorldInitialized => _initialized;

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
            if (IsServer && !_configured.Value) ServerConfigure(GameSession.Settings.worldSeed, GameSession.Settings.worldSizeMeters);
            if (_configured.Value) InitializeWorld();
            else _configured.OnValueChanged += OnConfigured;
        }

        public override void OnNetworkDespawn() => _configured.OnValueChanged -= OnConfigured;

        private void OnConfigured(bool previous, bool value)
        {
            if (value) InitializeWorld();
        }

        private void InitializeWorld()
        {
            if (_initialized) return;
            if (_generator == null) { Debug.LogError("[WorldState] No WorldGenerator found in the scene."); return; }
            _initialized = true;
            _generator.Initialize(_seed.Value, _worldSize.Value);
            CreateWater();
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
