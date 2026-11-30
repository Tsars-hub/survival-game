using UnityEngine;

namespace DeadAlive.World
{
    [CreateAssetMenu(menuName = "Dead Alive/Biome Definition", fileName = "Biome")]
    public class BiomeDefinition : ScriptableObject
    {
        public BiomeType type;
        public string displayName;
        [Tooltip("Probability (0-1) a tree is placed per 8x8 m cell.")] [Range(0f, 1f)] public float treeDensity = 0.1f;
        [Tooltip("Indices into WorldGenSettings.treePrefabs.")] public int[] treePrototypeIndices = { 0 };
        [Tooltip("Average daytime temperature in °C at sea level.")] public float baseTemperatureC = 16f;
        [Tooltip("Multiplier for wilderness zombie spawns (rural wanderers).")] public float wildZombieDensity = 0.2f;
        [Tooltip("Multiplier for wildlife spawns (Milestone 4).")] public float wildlifeDensity = 1f;
    }
}
