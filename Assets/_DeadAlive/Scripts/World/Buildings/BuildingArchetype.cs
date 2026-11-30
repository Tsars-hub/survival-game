using System;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>Appended values only (serialized as int).</summary>
    public enum RoofStyle { Flat, Gable, Hip, Sawtooth }
    /// <summary>Main block + wings at the back: L = one side wing, T = centred wing, U = two side wings.</summary>
    public enum FootprintShape { Rect, L, T, U }
    /// <summary>Rooms = weighted room split. Corridor = double-loaded corridor with repeated room modules.</summary>
    public enum LayoutStyle { Rooms, Corridor }
    /// <summary>Zombie outfit set spawned near this building (greybox: tint). M12 swaps in real outfits.</summary>
    public enum ZombieOutfit : byte { Civilian, Police, Medic, Worker, Inmate, Soldier, Firefighter, Farmer }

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
        [Header("Shape & layout (A13)")]
        public FootprintShape shape = FootprintShape.Rect;
        [Tooltip("Wing depth range behind the main block (m).")] public Vector2 wingDepthRange = new Vector2(6f, 9f);
        [Tooltip("Wing width as a fraction of the main width.")] [Range(0.2f, 0.6f)] public float wingWidthFraction = 0.4f;
        public LayoutStyle layout = LayoutStyle.Rooms;
        [Tooltip("Corridor layouts: width of one repeated room module (m).")] public float moduleWidth = 4f;
        [Tooltip("Corridor layouts: room type of the repeated modules (hotel room, classroom, cell…).")] public RoomType moduleRoom;
        [Tooltip("Number of wide front openings (service bays, barn doors) when wideFrontDoor is set.")] [Range(1, 4)] public int wideDoorCount = 1;

        [Header("Dressing (A13)")]
        [Tooltip("Exposed roof trusses in tall open halls.")] public bool trusses;
        public bool porch;
        [Tooltip("Decorative balconies on upper floors (front).")] public bool balconies;
        [Tooltip("External fire escape on the right side (multi-storey).")] public bool fireEscape;
        [Tooltip("Low fence around the yard (gap at the front).")] public bool fence;
        public ZombieOutfit outfit = ZombieOutfit.Civilian;

        /// <summary>Largest overall footprint (x = width along the street, y = depth incl. wings).</summary>
        public Vector2 MaxFootprint => new Vector2(widthRange.y, depthRange.y + (shape == FootprintShape.Rect ? 0f : wingDepthRange.y));

        [Tooltip("Facade tint variants (greybox).")]public Color[] wallColors = { new Color(0.78f, 0.74f, 0.66f), new Color(0.62f, 0.66f, 0.7f), new Color(0.72f, 0.6f, 0.5f) };
    }
}
