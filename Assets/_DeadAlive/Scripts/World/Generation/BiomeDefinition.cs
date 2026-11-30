using UnityEngine;

namespace DeadAlive.World
{
    [CreateAssetMenu(menuName = "Dead Alive/Biome Definition", fileName = "Biome")]
    public class BiomeDefinition : ScriptableObject
    {
        public BiomeType type;
        public string displayName;
        [Tooltip("Legacy M1 value (probability per 8x8 m cell). Unused once densityRange is set.")] [Range(0f, 1f)] public float treeDensity = 0.1f;
        [Tooltip("Legacy M1 value: indices into WorldGenSettings.treePrefabs. Replaced by speciesWeights.")] public int[] treePrototypeIndices = { 0 };

        [Header("Forest (M2 A12)")]
        [Tooltip("Trees per hectare: x = sparse parts of the biome, y = dense cores (scaled by cluster noise).")]
        public Vector2 densityRange = new Vector2(0f, 0f);
        [Tooltip("Relative weight per species, index-aligned with WorldGenSettings.treeSpecies.")]
        public float[] speciesWeights = new float[0];
        [Tooltip("Undergrowth instances (bushes, ferns, logs, rocks...) per hectare at full canopy density.")]
        public float undergrowthDensity = 0f;
        [Tooltip("Grass detail density multiplier 0..1.")] [Range(0f, 1f)] public float grassDensity = 0.5f;
        [Tooltip("Height (m) above which trees thin out and stop.")] public float treeLine = 520f;
        [Tooltip("Average daytime temperature in °C at sea level.")] public float baseTemperatureC = 16f;
        [Tooltip("Multiplier for wilderness zombie spawns (rural wanderers).")] public float wildZombieDensity = 0.2f;
        [Tooltip("Multiplier for wildlife spawns (Milestone 4).")] public float wildlifeDensity = 1f;
    }
}
