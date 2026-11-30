using System.Collections.Generic;
using DeadAlive.Core;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Facade over the deterministic world description: a <see cref="WorldLayout"/> (rivers, lakes, roads,
    /// settlements) plus its native acceleration structure used by terrain jobs and gameplay queries.
    /// The WorldStreamer turns it into tiles; tile content providers add water, roads and buildings.
    /// </summary>
    public class WorldGenerator : MonoBehaviour
    {
        [Header("Data")]
        [SerializeField] private WorldGenSettings _settings;
        [SerializeField] private BuildingCatalog _catalog;
        [SerializeField] private HydrologySettings _hydrology;
        [SerializeField] private RoadSettings _roads;
        [SerializeField] private SettlementDensityProfile _density;
        [SerializeField] private NameParts _names;

        private LayoutNative _native;
        private WorldLayout _layout;
        private readonly List<SettlementData> _settlements = new List<SettlementData>();

        public WorldGenSettings Settings => _settings;
        public BuildingCatalog Catalog => _catalog;
        public HydrologySettings Hydrology => _hydrology;
        public RoadSettings RoadSettings => _roads;
        public bool IsInitialized { get; private set; }
        public int Seed { get; private set; }
        public int WorldSize { get; private set; }
        public WorldGenParams Params { get; private set; }
        public WorldLayout Layout => _layout;
        public LayoutNative Native => _native;
        public IReadOnlyList<SettlementData> Settlements => _settlements;
        public int TilesPerSide => Mathf.Max(1, WorldSize / _settings.tileSize);
        public float HalfSize => WorldSize * 0.5f;

        public event System.Action Initialized;

        private void Awake() => Services.Register(this);

        private void OnDestroy()
        {
            Services.Unregister(this);
            DisposeNative();
        }

        private void DisposeNative()
        {
            if (_native.IsCreated) _native.Dispose();
            _native = default;
        }

        public LayoutInputs CreateInputs() => new LayoutInputs
        {
            world = _settings, hydrology = _hydrology, roads = _roads, catalog = _catalog, density = _density, names = _names
        };

        /// <summary>Generates the layout locally (blocking). Used by host/editor paths without a pre-built layout.</summary>
        public void Initialize(int seed, int worldSize)
        {
            var inputs = CreateInputs();
            if (!inputs.IsValid) { Debug.LogError("[WorldGenerator] Missing WorldGen/Hydrology/Road settings."); return; }
            var layout = WorldLayoutBuilder.BuildBlocking(seed, worldSize, inputs, out var builder);
            var sb = new System.Text.StringBuilder();
            foreach (var kv in builder.StageMs) sb.Append(kv.Key).Append(' ').Append(kv.Value.ToString("F0")).Append(" ms, ");
            Debug.Log($"[WorldGenerator] Built layout locally: {sb}");
            Initialize(layout);
        }

        /// <summary>Initializes from a finished layout (generated locally, loaded from a save or received from the server).</summary>
        public void Initialize(WorldLayout layout)
        {
            DisposeNative();
            _settlements.Clear();
            _layout = layout;
            Seed = layout.seed;
            WorldSize = layout.worldSize;
            Params = _settings.BuildParams(layout.seed, layout.worldSize);
            _native = LayoutNative.Build(layout, _settings.seaLevel, _hydrology, _roads, Allocator.Persistent);
            _settlements.AddRange(layout.settlements);

            IsInitialized = true;
            Debug.Log($"[WorldGenerator] Initialized seed {Seed}, size {WorldSize} m: {layout.rivers.Count} rivers, {layout.lakes.Count} lakes, " +
                      $"{layout.roads.Count} roads, {_settlements.Count} settlement(s), hash {LayoutHash.ToHex(layout.contentHash)}.");
            Initialized?.Invoke();
        }

        #region Queries
        public float HeightAt(float x, float z) => TerrainComposer.Height(Params, _native, x, z);
        public float HeightAt(Vector3 p) => HeightAt(p.x, p.z);
        public BiomeType BiomeAt(Vector3 p) => TerrainComposer.Biome(Params, _native, p.x, p.z, HeightAt(p.x, p.z));
        /// <summary>Water surface (sea, lake or river) at the XZ position; at least sea level.</summary>
        public float WaterLevelAt(float x, float z) => Mathf.Max(Params.seaLevel, TerrainComposer.WaterLevel(_native, x, z));
        public bool IsUnderwater(Vector3 p) => HeightAt(p.x, p.z) < WaterLevelAt(p.x, p.z);
        public SurfaceInfo SurfaceAt(float x, float z) => TerrainComposer.Surface(_native, x, z, HeightAt(x, z));
        public float SeaLevel => _settings.seaLevel;

        public float SlopeAt(float x, float z, float d = 2f)
        {
            float dx = (HeightAt(x + d, z) - HeightAt(x - d, z)) / (2f * d);
            float dz = (HeightAt(x, z + d) - HeightAt(x, z - d)) / (2f * d);
            return Mathf.Atan(Mathf.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;
        }

        /// <summary>Base ambient temperature (°C) from biome + altitude lapse rate. Time-of-day is added by TimeOfDayManager.</summary>
        public float BaseTemperatureAt(Vector3 p)
        {
            float h = HeightAt(p.x, p.z);
            var biome = TerrainComposer.Biome(Params, _native, p.x, p.z, h);
            var def = _settings.GetBiome(biome);
            float baseC = def != null ? def.baseTemperatureC : 15f;
            return baseC - Mathf.Max(0f, h - Params.seaLevel) * 0.0065f;
        }

        public Vector2Int WorldToTile(Vector3 p)
        {
            int t = TilesPerSide;
            int x = Mathf.FloorToInt((p.x + HalfSize) / _settings.tileSize);
            int z = Mathf.FloorToInt((p.z + HalfSize) / _settings.tileSize);
            return new Vector2Int(Mathf.Clamp(x, 0, t - 1), Mathf.Clamp(z, 0, t - 1));
        }

        public Vector2 TileOrigin(int tx, int tz) => new Vector2(-HalfSize + tx * _settings.tileSize, -HalfSize + tz * _settings.tileSize);

        /// <summary>Settlement whose bounds (inflated by <paramref name="extra"/>) contain p; the closest one wins.</summary>
        public SettlementData GetSettlementAt(Vector3 p, float extra = 0f)
        {
            SettlementData best = null; float bestD = float.MaxValue;
            foreach (var s in _settlements)
            {
                float d = s.DistanceToBounds(p);
                if (d <= extra && d < bestD) { bestD = d; best = s; }
            }
            return best;
        }

        /// <summary>Deterministic dry-land spawn point, 180-450 m away from the first settlement.</summary>
        public Vector3 FindSpawnPoint(uint salt)
        {
            var rng = new DeterministicRandom(StableHash.Combine((uint)Seed, salt ^ 0xA5A5u));
            Vector3 anchor = _settlements.Count > 0 ? _settlements[0].center : Vector3.zero;
            for (int i = 0; i < 400; i++)
            {
                float dist = rng.Range(180f, 450f);
                float ang = rng.Range(0f, Mathf.PI * 2f);
                float x = anchor.x + Mathf.Cos(ang) * dist, z = anchor.z + Mathf.Sin(ang) * dist;
                if (Mathf.Abs(x) > HalfSize - 300f || Mathf.Abs(z) > HalfSize - 300f) continue;
                float h = HeightAt(x, z);
                if (h < WaterLevelAt(x, z) + 2f || SlopeAt(x, z) > 18f) continue;
                return new Vector3(x, h + 1.2f, z);
            }
            return new Vector3(anchor.x, HeightAt(anchor.x, anchor.z) + 1.2f, anchor.z);
        }
        #endregion
    }
}
