using System;
using DeadAlive.Core;
using UnityEngine;

namespace DeadAlive.Gameplay.Items
{
    public enum ItemCategory { Food, Drink, Medical, Tool, MeleeWeapon, Firearm, Ammo, Clothing, Backpack, Light, Material, Misc }

    public enum EquipSlot { None = 0, Head, Torso, Vest, Back, Belt, Legs, Feet, Hands }

    [Flags]
    public enum ItemTag
    {
        None = 0,
        CanOpener = 1 << 0,
        Sharp = 1 << 1,
        Blunt = 1 << 2,
        FireStarter = 1 << 3,
        Battery = 1 << 4,
        Canned = 1 << 5,
        DirtyWater = 1 << 6,
        Bandage = 1 << 7,
        BuildingMaterial = 1 << 8,
        LightSource = 1 << 9,
        Sleepable = 1 << 10
    }

    public enum Rarity { Common, Uncommon, Rare, VeryRare, Legendary }

    [Serializable]
    public struct ConsumableEffect
    {
        public float hunger;
        public float thirst;
        public float health;
        public float stamina;
        public float fatigue;
        public float bodyTemp;
        [Tooltip("Number of bleeding wounds stopped.")] public int stopsBleeding;
        [Tooltip("Chance of getting sick (Milestone 3 hook). Logged only in M1.")] [Range(0, 1)] public float sicknessChance;
    }

    [Serializable]
    public struct MeleeStats
    {
        public float damage;
        public float reach;
        public float staminaCost;
        public float cooldown;
        public DamageType damageType;
        public float durabilityLossPerHit;
        public float noiseRadius;
        [Range(0, 1)] public float bleedChance;
    }

    [CreateAssetMenu(menuName = "Dead Alive/Items/Item Definition", fileName = "Item")]
    public class ItemDefinition : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Stable ID used by saves and loot tables. Never change after release.")]
        public string id;
        public string displayName;
        [TextArea] public string description;
        public Sprite icon;
        [Tooltip("Color used by the placeholder UI icon when no sprite is set.")]
        public Color iconColor = Color.gray;
        public GameObject worldPrefab;
        public ItemCategory category;
        public ItemTag tags;
        public Rarity rarity;

        [Header("Physical")]
        [Min(0f)] public float weightKg = 0.2f;
        [Tooltip("Grid size (width x height) in inventory cells.")]
        public Vector2Int size = Vector2Int.one;
        [Min(1)] public int maxStack = 1;
        [Tooltip("0 = item has no durability.")]
        public float maxCondition = 100f;

        [Header("Use")]
        [Tooltip("Seconds of holding to use (eat, drink, bandage).")]
        public float useTime = 0f;
        public bool consumable;
        public ConsumableEffect effect;
        [Tooltip("An item with any of these tags must be in the inventory to use this item (e.g. can opener).")]
        public ItemTag requiredToolTags;
        [Tooltip("Item left behind after use (e.g. empty bottle).")]
        public ItemDefinition leavesItem;

        [Header("Equipment")]
        public EquipSlot equipSlot;
        [Tooltip("Storage grid provided when equipped (0x0 = none).")]
        public Vector2Int containerSize;
        public float carryBonusKg;
        [Tooltip("Thermal insulation (Milestone 3).")]
        public float insulation;

        [Header("Melee")]
        public bool isMeleeWeapon;
        public MeleeStats melee;

        [Header("Power / Light")]
        [Tooltip("Max charge for battery-powered items (0 = not powered).")]
        public float maxCharge;
        [Tooltip("Charge used per real second while active.")]
        public float chargeDrainPerSecond;

        public bool IsStackable => maxStack > 1;
        public bool HasContainer => containerSize.x > 0 && containerSize.y > 0;
        public bool HasTag(ItemTag t) => (tags & t) != 0;

        public string GetUseVerb() => category switch
        {
            ItemCategory.Food => "Eat",
            ItemCategory.Drink => "Drink",
            ItemCategory.Medical => "Use",
            _ => "Use"
        };
    }
}
