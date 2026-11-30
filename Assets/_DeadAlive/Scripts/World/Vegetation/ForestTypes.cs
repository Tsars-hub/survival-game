using System;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.World
{
    public enum TreeSizeClass : byte { Sapling, Young, Mature }

    /// <summary>One tree species = one terrain tree prototype.</summary>
    [Serializable]
    public struct TreeSpecies
    {
        public string id;
        public GameObject prefab;
        [Tooltip("Minimum distance (m) to the nearest other tree for a mature specimen.")] public float minSpacing;
        [Tooltip("Base scale multiplier of a mature tree.")] public float scale;
    }

    /// <summary>Instanced undergrowth piece (bush, sapling, fern, log, stump, boulder).</summary>
    [Serializable]
    public struct UndergrowthEntry
    {
        public string id;
        public Mesh mesh;
        public Material material;
        public Vector2 scaleRange;
        [Tooltip("Relative spawn weight.")] public float weight;
        [Tooltip("0 = spawns anywhere vegetation allows, 1 = only under forest canopy.")] [Range(0f, 1f)] public float forestBias;
        [Tooltip("Logs/boulders get pooled colliders near players.")] public bool collider;
        [Tooltip("Box collider size at scale 1 (local, mesh space).")] public Vector3 colliderSize;
        [Tooltip("Collider centre at scale 1.")] public Vector3 colliderCenter;
        [Tooltip("Max render distance (m).")] public float drawDistance;
        [Tooltip("Align random yaw only (false) or allow tilting to lie on the ground (logs).")] public bool lying;
    }

    /// <summary>
    /// Blittable forest parameters + per-biome/per-species lookup tables for Burst jobs and managed queries.
    /// Built from <see cref="WorldGenSettings"/> and the seed; identical on every peer.
    /// </summary>
    public struct ForestNative : IDisposable
    {
        public float ClusterFreq, ClearingFreq, ClearingThreshold, EdgeBand, CellSize;
        public float2 OffCluster, OffClearing;
        public float SaplingShare, YoungShare;
        public int SpeciesCount;
        /// <summary>Per BiomeType: x = min trees/ha, y = max trees/ha, z = tree line (m), w = undergrowth/ha.</summary>
        [ReadOnly] public NativeArray<float4> Biome;
        /// <summary>Per BiomeType: grass density 0..1.</summary>
        [ReadOnly] public NativeArray<float> Grass;
        /// <summary>[biome * SpeciesCount + s]: cumulative normalised species weights (last = 1, all 0 = no trees).</summary>
        [ReadOnly] public NativeArray<float> SpeciesCdf;
        /// <summary>Per species: x = min spacing (m), y = base scale.</summary>
        [ReadOnly] public NativeArray<float2> Species;

        public bool IsCreated => Biome.IsCreated;
        public const int BiomeCount = 8;

        public void Dispose()
        {
            if (Biome.IsCreated) Biome.Dispose();
            if (Grass.IsCreated) Grass.Dispose();
            if (SpeciesCdf.IsCreated) SpeciesCdf.Dispose();
            if (Species.IsCreated) Species.Dispose();
        }

        /// <summary>Picks a species for the biome from a 0..1 roll, or -1 if the biome has no species weights.</summary>
        public int PickSpecies(int biome, float roll)
        {
            if (SpeciesCount == 0) return -1;
            int b = biome * SpeciesCount;
            if (SpeciesCdf[b + SpeciesCount - 1] <= 0f) return -1;
            for (int s = 0; s < SpeciesCount; s++) if (roll <= SpeciesCdf[b + s]) return s;
            return SpeciesCount - 1;
        }
    }
}
