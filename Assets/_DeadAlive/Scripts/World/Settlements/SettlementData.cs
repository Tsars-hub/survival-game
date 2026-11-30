using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadAlive.World
{
    public enum SettlementType { RuralHamlet, Town, City, Industrial, Farm, Remote }

    [Serializable]
    public struct LotData
    {
        /// <summary>BuildingCatalog id (Prefab) or BuildingArchetype id (Generated).</summary>
        public string buildingId;
        public Vector3 position;
        public float yaw;
        /// <summary>Lot footprint (x = width along frontage, y = depth) in meters.</summary>
        public Vector2 size;
        /// <summary>Deterministic per-lot seed used by the building generator.</summary>
        public uint seed;
        public LotKind kind;
    }

    [Serializable]
    public class SettlementData
    {
        public int id;
        public string name;
        public SettlementType type;
        public Vector3 center;
        public float radius;
        /// <summary>Loot quality tier (0 = rural ... 3 = military). Multiplies rare loot weights.</summary>
        public int lootTier;
        /// <summary>Max zombies alive at once when players are nearby (before server density multiplier).</summary>
        public int zombieBudget;
        public List<LotData> lots = new List<LotData>();
        public List<RoadSegment> roads = new List<RoadSegment>();

        [Header("M2 layout")]
        /// <summary>Axis-aligned world-space bounds (XZ) covering all lots and streets.</summary>
        public Vector2 boundsMin, boundsMax;
        /// <summary>Street grid orientation in degrees.</summary>
        public float yaw;
        /// <summary>Points where external roads enter the settlement.</summary>
        public List<Vector2> entrances = new List<Vector2>();
        public List<FieldRect> fields = new List<FieldRect>();

        public bool ContainsXZ(Vector3 p, float extra = 0f) =>
            p.x >= boundsMin.x - extra && p.x <= boundsMax.x + extra && p.z >= boundsMin.y - extra && p.z <= boundsMax.y + extra;

        /// <summary>Distance from p to the settlement bounds on the XZ plane (0 if inside).</summary>
        public float DistanceToBounds(Vector3 p)
        {
            float dx = Mathf.Max(boundsMin.x - p.x, 0f, p.x - boundsMax.x);
            float dz = Mathf.Max(boundsMin.y - p.z, 0f, p.z - boundsMax.y);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }

    /// <summary>Where in a settlement a building type may appear.</summary>
    [Flags]
    public enum BuildingZone
    {
        /// <summary>Civic (128) = service buildings, normally placed through required sets. Campground (256) = A13 special sites.</summary>
        Civic = 128, Campground = 256,
        None = 0, Residential = 1, Commercial = 2, Outskirts = 4, Farm = 8, Industrial = 16, Remote = 32, Apartment = 64
    }

    [Serializable]
    public class BuildingEntry
    {
        public string id;
        public GameObject prefab;
        [Tooltip("Relative spawn weight inside settlements.")] public float weight = 1f;
        [Tooltip("How many zombies this building contributes to the settlement budget.")] public int zombieWeight = 2;
        [Tooltip("Footprint (x = width along the street, y = depth) in meters, front facing +Z.")] public Vector2 footprint = new Vector2(10f, 10f);
        [Tooltip("Zones this prefab may be placed in.")] public BuildingZone zones = BuildingZone.Residential;
    }
    }
