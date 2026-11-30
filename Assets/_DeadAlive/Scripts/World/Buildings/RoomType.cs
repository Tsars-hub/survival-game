using System;
using UnityEngine;

namespace DeadAlive.World
{
    [Serializable]
    public struct FurnitureRule
    {
        [Tooltip("Socket id in the BuildingKit (e.g. Container_KitchenCabinet, Bed, Prop_Table).")] public string socketId;
        public Vector2Int count;
        [Tooltip("Place against a wall (true) or free-standing in the room (false).")] public bool againstWall;
    }

    /// <summary>Room category: drives furnishing and loot via socket prefabs.</summary>
    [CreateAssetMenu(menuName = "Dead Alive/World/Room Type", fileName = "Room")]
    public class RoomType : ScriptableObject
    {
        public string id;
        public FurnitureRule[] furniture;
        [Tooltip("Vault/armory/back room: entered through a security door that always spawns locked (M3 keys/lockpicks).")]
        public bool locked;
        [Tooltip("Floor tint for readability in greybox.")] public Color floorColor = new Color(0.45f, 0.4f, 0.35f);
    }
}
