using System;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// A furnishing socket. With a prefab it instantiates a Gameplay object (loot container, bed, …) –
    /// World never references Gameplay types directly. Without a prefab it becomes a greybox prop box.
    /// </summary>
    [Serializable]
    public class SocketEntry
    {
        public string id;
        [Tooltip("Optional prefab (LootContainer, SleepSpot…). Origin at floor level, front facing +Z.")] public GameObject prefab;
        [Tooltip("Footprint (x along the wall, y height, z depth) used for placement and greybox props.")] public Vector3 size = new Vector3(1f, 1f, 0.6f);
        [Tooltip("Greybox prop material slot when no prefab is set (5 = furniture, 6 = metal).")] public int propSlot = GreyboxMeshKit.MatFurniture;
    }

    [CreateAssetMenu(menuName = "Dead Alive/World/Building Kit", fileName = "BuildingKit")]
    public class BuildingKit : ScriptableObject
    {
        [Header("Materials (GreyboxMeshKit slot order)")]
        [Tooltip("Wall, Floor, Roof, Trim, Glass, Furniture, Metal")] public Material[] materials = new Material[GreyboxMeshKit.SlotCount];

        [Header("Openings")]
        [Tooltip("Door prefab (Door component). Origin at the bottom centre of a 1 m wide, 2.1 m high opening; local X runs along the wall.")]
        public GameObject door;
        [Tooltip("Security door for locked rooms (Door with 100 % locked chance). Falls back to the normal door.")]
        public GameObject lockedDoor;
        public float doorWidth = 1.0f;
        public float doorHeight = 2.1f;
        [Range(0f, 1f)] public float interiorDoorChance = 0.75f;

        [Header("Dimensions")]
        public float wallThickness = 0.2f;
        public float slabThickness = 0.2f;
        public float foundationDepth = 0.8f;

        [Header("Sockets")]
        public SocketEntry[] sockets;

        public SocketEntry GetSocket(string id)
        {
            if (sockets == null) return null;
            foreach (var s in sockets) if (s != null && s.id == id) return s;
            return null;
        }
    }

    }
