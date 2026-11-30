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
        [Tooltip("Tree prefabs used as terrain tree prototypes.")] public GameObject[] treePrefabs;
        public Material waterMaterial;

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
