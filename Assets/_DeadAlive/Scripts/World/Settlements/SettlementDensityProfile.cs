using System;
using UnityEngine;

namespace DeadAlive.World
{
    [Serializable]
    public struct SettlementTypeSpec
    {
        public SettlementType type;
        public Vector2Int count;
        [Tooltip("Target building count range.")] public Vector2Int buildings;
        [Tooltip("Footprint radius range (m).")] public Vector2 radius;
        [Tooltip("Max height range (m) across the footprint.")] public float maxRelief;
        [Tooltip("Extra gap (m) to any other settlement beyond both radii.")] public float spacing;
        public Vector2Int lootTier;
        [Tooltip("Zombies contributed per building (range, before server multiplier).")] public Vector2 zombiesPerBuilding;
        [Tooltip("Road class connecting this settlement to the network.")] public RoadClass link;
    }

    [CreateAssetMenu(menuName = "Dead Alive/World/Settlement Density Profile", fileName = "SettlementDensityProfile")]
    public class SettlementDensityProfile : ScriptableObject
    {
        [Tooltip("Placement order matters: earlier types get the best sites.")]
        public SettlementTypeSpec[] types =
        {
            new SettlementTypeSpec { type = SettlementType.City, count = new Vector2Int(2, 2), buildings = new Vector2Int(80, 120), radius = new Vector2(330f, 400f), maxRelief = 34f, spacing = 1400f, lootTier = new Vector2Int(2, 2), zombiesPerBuilding = new Vector2(1.2f, 1.6f), link = RoadClass.Highway },
            new SettlementTypeSpec { type = SettlementType.Town, count = new Vector2Int(8, 10), buildings = new Vector2Int(25, 50), radius = new Vector2(170f, 240f), maxRelief = 26f, spacing = 650f, lootTier = new Vector2Int(1, 1), zombiesPerBuilding = new Vector2(0.9f, 1.2f), link = RoadClass.Highway },
            new SettlementTypeSpec { type = SettlementType.Industrial, count = new Vector2Int(4, 6), buildings = new Vector2Int(6, 14), radius = new Vector2(110f, 160f), maxRelief = 14f, spacing = 350f, lootTier = new Vector2Int(1, 1), zombiesPerBuilding = new Vector2(0.8f, 1f), link = RoadClass.Secondary },
            new SettlementTypeSpec { type = SettlementType.RuralHamlet, count = new Vector2Int(16, 22), buildings = new Vector2Int(5, 12), radius = new Vector2(70f, 110f), maxRelief = 22f, spacing = 380f, lootTier = new Vector2Int(0, 1), zombiesPerBuilding = new Vector2(0.6f, 0.9f), link = RoadClass.Secondary },
            new SettlementTypeSpec { type = SettlementType.Farm, count = new Vector2Int(30, 40), buildings = new Vector2Int(3, 6), radius = new Vector2(60f, 90f), maxRelief = 20f,spacing = 220f, lootTier = new Vector2Int(0, 0), zombiesPerBuilding = new Vector2(0.3f, 0.6f), link = RoadClass.Dirt },
            new SettlementTypeSpec { type = SettlementType.Remote, count = new Vector2Int(40, 60), buildings = new Vector2Int(1, 2), radius = new Vector2(22f, 34f), maxRelief = 10f, spacing = 160f, lootTier = new Vector2Int(0, 0), zombiesPerBuilding = new Vector2(0f, 0.5f), link = RoadClass.Dirt },
        };

        [Header("Global constraints")]
        [Tooltip("Minimum distance (m) from the world edge.")] public float edgeMargin = 900f;
        [Tooltip("Minimum height above the local water level (m).")] public float minAboveWater = 3f;
        [Tooltip("Rivers may cross the outer part of cities/towns beyond this fraction of the radius.")] [Range(0f, 1f)] public float riverCoreFraction = 0.45f;

        public bool TryGet(SettlementType t, out SettlementTypeSpec spec)
        {
            foreach (var s in types) if (s.type == t) { spec = s; return true; }
            spec = default;
            return false;
        }
    }
}
