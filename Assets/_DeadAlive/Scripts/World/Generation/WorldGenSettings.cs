using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.World
{
    public enum BiomeType : byte { Ocean, Lake, Beach, Plains, Forest, Hills, Mountains, Swamp }

    /// <summary>Terrain layer indices used by the splat job. WorldGenSettings.terrainLayers must follow this order.</summary>
    public static class TerrainLayerIndex
    {
        public const int Grass = 0, DryGrass = 1, ForestFloor = 2, Rock = 3, Sand = 4, Mud = 5, Snow = 6, Asphalt = 7;
        public const int Count = 8;
    }

    [CreateAssetMenu(menuName = "Dead Alive/World Gen Settings", fileName = "WorldGenSettings")]
    public class WorldGenSettings : ScriptableObject
    {
        [Header("Dimensions")]
        [Tooltip("Edge length of one terrain tile in meters.")] public int tileSize = 512;
        [Tooltip("Heightmap resolution per tile (2^n + 1).")] public int heightmapResolution = 513;
        [Tooltip("Alphamap (splat) resolution per tile.")] public int alphamapResolution = 256;
        public float maxHeight = 700f;
        public float seaLevel = 40f;
        [Tooltip("Distance from the world edge over which land falls into the ocean.")] public float coastWidth = 700f;

        [Header("Noise frequencies (1/m) & amplitudes (m)")]
        public float continentFrequency = 1f / 2600f;
        public float continentAmplitude = 45f;
        public float hillFrequency = 1f / 700f;
        public float hillAmplitude = 70f;
        public float mountainMaskFrequency = 1f / 3200f;
        [Range(-1f, 1f)] public float mountainThreshold = 0.25f;
        public float mountainFrequency = 1f / 1100f;
        public float mountainAmplitude = 480f;
        public float warpFrequency = 1f / 1800f;
        public float warpAmplitude = 260f;
        public float lakeFrequency = 1f / 1300f;
        [Range(0f, 1f)] public float lakeThreshold = 0.62f;
        [Tooltip("M1 noise lakes carved below sea level. M2 derives lakes from hydrology instead; leave off.")]
        public bool legacyNoiseLakes = false;
        public float moistureFrequency= 1f / 1500f;
        public float detailFrequency = 1f / 60f;
        public float detailAmplitude = 1.5f;

        [Header("Biomes & Vegetation")]
        public BiomeDefinition[] biomes;
        [Tooltip("Must follow TerrainLayerIndex order.")] public TerrainLayer[] terrainLayers;
        public Material terrainMaterial;
        [Tooltip("Legacy M1 tree prefabs (used only when treeSpecies is empty).")] public GameObject[] treePrefabs;
        public Material waterMaterial;

        [Header("Forests (M2 A12)")]
        [Tooltip("Tree species = terrain tree prototypes (index-aligned with BiomeDefinition.speciesWeights).")]
        public TreeSpecies[] treeSpecies = new TreeSpecies[0];
        [Tooltip("Jittered placement grid cell (m). 4 m = 625 candidate cells per hectare.")] public float treeCellSize = 4f;
        [Tooltip("Cluster noise frequency (1/m): thick stands vs thinner parts.")] public float forestClusterFrequency = 1f / 350f;
        [Tooltip("Clearing/meadow noise frequency (1/m).")] public float forestClearingFrequency = 1f / 260f;
        [Tooltip("Clearing noise (0..1) above which the canopy opens up.")] [Range(0f, 1f)] public float forestClearingThreshold = 0.68f;
        [Tooltip("Moisture band over which forest edges thin out (≈ 40–80 m).")] public float forestEdgeBand = 0.05f;
        [Tooltip("Share of saplings / young trees (rest are mature).")] public Vector2 saplingYoungShare = new Vector2(0.15f, 0.35f);
        [Tooltip("Upper bound of tree instances per tile.")] public int maxTreesPerTile = 25000;

        [Header("Undergrowth & grass (M2 A12)")]
        public UndergrowthEntry[] undergrowth = new UndergrowthEntry[0];
        [Tooltip("Undergrowth instances per hectare outside forests (scaled by biome).")] public float undergrowthOpenShare = 0.15f;
        [Tooltip("Grass detail prototypes (prefabs with a single mesh). 0 = green grass, 1 = dry tufts.")]
        public GameObject[] grassPrefabs = new GameObject[0];
        public int grassDetailResolution = 256;
        public float grassDistance = 110f;
        [Tooltip("Max detail instances per grass cell (2 m) at full density.")] public int grassMaxPerCell = 6;

        [Header("Streaming")]
        public float clientLoadRadius = 1100f;
        public float clientUnloadRadius = 1450f;
        public float serverLoadRadius = 600f;
        public float serverUnloadRadius = 800f;
        public float terrainPixelError = 6f;

        public BiomeDefinition GetBiome(BiomeType t)
        {
            if (biomes != null) foreach (var b in biomes) if (b != null && b.type == t) return b;
            return null;
        }

        public bool HasSpecies => treeSpecies != null && treeSpecies.Length > 0;

        /// <summary>Native forest lookup tables. Caller disposes.</summary>
        public ForestNative BuildForest(int seed, Allocator alloc)
        {
            var rng = new Core.DeterministicRandom((uint)seed * 2654435761u + 97u);
            int sc = HasSpecies ? treeSpecies.Length : 0;
            var f = new ForestNative
            {
                ClusterFreq = forestClusterFrequency, ClearingFreq = forestClearingFrequency,
                ClearingThreshold = forestClearingThreshold, EdgeBand = Mathf.Max(0.001f, forestEdgeBand),
                CellSize = Mathf.Max(1f, treeCellSize),
                OffCluster = new float2(rng.Range(-9000f, 9000f), rng.Range(-9000f, 9000f)),
                OffClearing = new float2(rng.Range(-9000f, 9000f), rng.Range(-9000f, 9000f)),
                SaplingShare = saplingYoungShare.x, YoungShare = saplingYoungShare.y,
                SpeciesCount = sc,
                Biome = new NativeArray<float4>(ForestNative.BiomeCount, alloc),
                Grass = new NativeArray<float>(ForestNative.BiomeCount, alloc),
                SpeciesCdf = new NativeArray<float>(math.max(1, ForestNative.BiomeCount * sc), alloc),
                Species = new NativeArray<float2>(math.max(1, sc), alloc)
            };
            for (int s = 0; s < sc; s++)
                f.Species[s] = new float2(Mathf.Max(0.5f, treeSpecies[s].minSpacing), treeSpecies[s].scale > 0f ? treeSpecies[s].scale : 1f);
            for (int b = 0; b < ForestNative.BiomeCount; b++)
            {
                var def = GetBiome((BiomeType)b);
                if (def == null) continue;
                f.Biome[b] = new float4(def.densityRange.x, def.densityRange.y, def.treeLine, def.undergrowthDensity);
                f.Grass[b] = def.grassDensity;
                if (sc == 0) continue;
                float total = 0f;
                for (int s = 0; s < sc; s++) total += def.speciesWeights != null && s < def.speciesWeights.Length ? Mathf.Max(0f, def.speciesWeights[s]) : 0f;
                float acc = 0f;
                for (int s = 0; s < sc; s++)
                {
                    float w = def.speciesWeights != null && s < def.speciesWeights.Length ? Mathf.Max(0f, def.speciesWeights[s]) : 0f;
                    acc += total > 0f ? w / total : 0f;
                    f.SpeciesCdf[b * sc + s] = total > 0f ? (s == sc - 1 ? 1f : acc) : 0f;
                }
            }
            return f;
        }

        public WorldGenParams BuildParams(int seed, int worldSize)
        {
            var rng = new Core.DeterministicRandom((uint)seed * 747796405u + 2891336453u);
            float2 Off() => new float2(rng.Range(-10000f, 10000f), rng.Range(-10000f, 10000f));
            return new WorldGenParams
            {
                worldSize = worldSize, maxHeight = maxHeight, seaLevel = seaLevel, coastWidth = coastWidth,
                continentFreq = continentFrequency, continentAmp = continentAmplitude,
                hillFreq = hillFrequency, hillAmp = hillAmplitude,
                mtnMaskFreq = mountainMaskFrequency, mtnThreshold = mountainThreshold,
                mtnFreq = mountainFrequency, mtnAmp = mountainAmplitude,
                warpFreq = warpFrequency, warpAmp = warpAmplitude,
                lakeFreq = lakeFrequency, lakeThreshold = lakeThreshold, legacyLakes = legacyNoiseLakes ? 1 : 0,
                moistFreq = moistureFrequency, detailFreq = detailFrequency, detailAmp = detailAmplitude,
                offWarpA = Off(), offWarpB = Off(), offContinent = Off(), offHill = Off(), offMtnMask = Off(),
                offMtn = Off(), offLake = Off(), offMoist = Off(), offDetail = Off()
            };
        }
    }

    /// <summary>Blittable copy of the generation parameters for Burst jobs.</summary>
    public struct WorldGenParams
    {
        public float worldSize, maxHeight, seaLevel, coastWidth;
        public float continentFreq, continentAmp, hillFreq, hillAmp;
        public float mtnMaskFreq, mtnThreshold, mtnFreq, mtnAmp;
        public float warpFreq, warpAmp, lakeFreq, lakeThreshold, moistFreq, detailFreq, detailAmp;
        public int legacyLakes;
        public float2 offWarpA, offWarpB, offContinent, offHill, offMtnMask, offMtn, offLake, offMoist, offDetail;
    }

    /// <summary>Area where terrain is blended to a fixed height (settlements, POIs).</summary>
    public struct FlattenZone
    {
        public float2 center;
        public float radius;
        public float falloff;
        public float height;
    }
}
