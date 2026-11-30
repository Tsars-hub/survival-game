using System;
using UnityEngine;

namespace DeadAlive.World
{
    public enum RoofStyle { Flat, Gable }

    [Serializable]
    public struct RoomSpec
    {
        public RoomType type;
        [Tooltip("Minimum floor area (m²).")] public float minArea;
        [Tooltip("Relative share of the remaining floor area.")] public float weight;
        public bool required;
        [Tooltip("Floor index (0 = ground). -1 = any floor.")] public int floor;
    }

    /// <summary>Recipe for the runtime building generator (footprint, floors, room program, look).</summary>
    [CreateAssetMenu(menuName = "Dead Alive/World/Building Archetype", fileName = "Archetype")]
    public class BuildingArchetype : ScriptableObject
    {
        public string id;
        public BuildingZone zones = BuildingZone.Residential;
        [Tooltip("Footprint width range along the street (m).")] public Vector2 widthRange = new Vector2(9f, 12f);
        [Tooltip("Footprint depth range (m).")] public Vector2 depthRange = new Vector2(8f, 10f);
        public Vector2Int floors = new Vector2Int(1, 1);
        public float floorHeight = 2.9f;
        public RoomSpec[] program;
        public RoofStyle roof = RoofStyle.Flat;
        [Tooltip("Large open interiors (warehouses, barns): no interior walls.")] public bool openPlan;
        [Tooltip("Wide front opening (garage/barn door).")] public bool wideFrontDoor;
        [Tooltip("Windows per 10 m of exterior wall.")] public float windowDensity = 2f;
        [Range(0f, 1f)] public float backDoorChance = 0.6f;
        [Tooltip("Flat roofs get a low parapet wall (commercial look).")] public bool parapet;
        public float zombieWeight = 3f;
        public float spawnWeight = 1f;
        [Tooltip("Facade tint variants (greybox).")] public Color[] wallColors = { new Color(0.78f, 0.74f, 0.66f), new Color(0.62f, 0.66f, 0.7f), new Color(0.72f, 0.6f, 0.5f) };
    }
}
