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
        [SerializeField] private BuildingLibrary _buildings;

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
            if (_forest.IsCreated) _forest.Dispose();
            _forest = default;
        }

        private ForestNative _forest;
        public ForestNative Forest => _forest;

        /// <summary>Canopy density (trees/ha) at the XZ position, 0 where trees are masked (roads, lots, water...).</summary>
        public float ForestDensityAt(float x, float z)
        {
            if (!IsInitialized) return 0f;
            float h = HeightAt(x, z);
            if (TerrainComposer.Surface(_native, x, z, h).blockTrees) return 0f;
            return TerrainComposer.ForestDensityAt(Params, _native, _forest, x, z, h);
        }

        public BuildingLibrary Buildings => _buildings;

        public LayoutInputs CreateInputs() => new LayoutInputs
        {
            world = _settings, hydrology = _hydrology, roads = _roads, catalog = _catalog, density = _density, names = _names,
            archetypes = _buildings != null ? _buildings.archetypes : null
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
            _forest = _settings.BuildForest(layout.seed, Allocator.Persistent);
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

        /// <summary>
        /// Deterministic rural spawn: a point 8–40 m beside a road, 300–900 m from the nearest town or city, outside
        /// every settlement, on dry and walkable ground. Falls back to any dry point near the map centre.
        /// </summary>
        public Vector3 FindSpawnPoint(uint salt)
        {
            var rng = new DeterministicRandom(StableHash.Combine((uint)Seed, salt ^ 0xA5A5u));
            var roads = _layout != null ? _layout.roads : null;
            if (roads != null && roads.Count > 0)
            {
                for (int i = 0; i < 600; i++)
                {
                    var road = roads[rng.Range(0, roads.Count)];
                    if (road.points.Count < 2 || road.cls == RoadClass.Street || road.cls == RoadClass.Trail) continue;
                    int k = rng.Range(0, road.points.Count - 1);
                    var a = road.points[k]; var b = road.points[k + 1];
                    var dir = new Vector2(b.x - a.x, b.z - a.z).normalized;
                    var side = new Vector2(-dir.y, dir.x) * (rng.Chance(0.5f) ? 1f : -1f);
                    float off = road.width * 0.5f + rng.Range(8f, 40f);
                    float x = a.x + side.x * off, z = a.z + side.y * off;
                    if (Mathf.Abs(x) > HalfSize - 400f || Mathf.Abs(z) > HalfSize - 400f) continue;
                    if (!IsRuralSpawnSite(x, z)) continue;
                    float h = HeightAt(x, z);
                    if (h < WaterLevelAt(x, z) + 1.5f || SlopeAt(x, z) > 18f) continue;
                    return new Vector3(x, h + 1.2f, z);
                }
            }
            for (int i = 0; i < 400; i++)
            {
                float x = rng.Range(-HalfSize * 0.5f, HalfSize * 0.5f), z = rng.Range(-HalfSize * 0.5f, HalfSize * 0.5f);
                float h = HeightAt(x, z);
                if (h < WaterLevelAt(x, z) + 2f || SlopeAt(x, z) > 18f || GetSettlementAt(new Vector3(x, 0, z), 30f) != null) continue;
                return new Vector3(x, h + 1.2f, z);
            }
            return new Vector3(0f, HeightAt(0f, 0f) + 1.2f, 0f);
        }

        private bool IsRuralSpawnSite(float x, float z)
        {
            var p = new Vector3(x, 0f, z);
            float nearestTown = float.MaxValue;
            foreach (var s in _settlements)
            {
                float d = s.DistanceToBounds(p);
                if (d < 40f) return false; // never inside or right next to any settlement
                if (s.type == SettlementType.Town || s.type == SettlementType.City) nearestTown = Mathf.Min(nearestTown, d);
            }
            return nearestTown >= 300f && nearestTown <= 900f;
        }
        #endregion
    }
}
