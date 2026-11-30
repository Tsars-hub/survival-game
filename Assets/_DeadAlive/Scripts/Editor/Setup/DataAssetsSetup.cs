using System.Collections.Generic;
using System.IO;
using DeadAlive.Core;
using DeadAlive.Gameplay.AI;
using DeadAlive.Gameplay.Items;
using DeadAlive.Gameplay.Loot;
using DeadAlive.Gameplay.Survival;
using UnityEditor;
using UnityEngine;

namespace DeadAlive.EditorTools
{
    /// <summary>Creates/updates the M1 data assets: survival config, items (+placeholder world prefabs), loot tables, zombies.</summary>
    public static class DataAssetsSetup
    {
        private const string Root = WorldAssetsSetup.Root;
        private const string StatsDir = Root + "/Data/Stats";
        private const string ItemsDir = Root + "/Data/Items";
        private const string LootDir = Root + "/Data/LootTables";
        private const string ZombieDir = Root + "/Data/Zombies";
        private const string ItemPrefabDir = Root + "/Prefabs/Items";
        private const string SettingsDir = Root + "/Data/Settings";

        private static readonly Dictionary<string, ItemDefinition> Items = new Dictionary<string, ItemDefinition>();

        [MenuItem("Dead Alive/Setup/Generate Data Assets")]
        public static void Generate()
        {
            foreach (var d in new[] { StatsDir, ItemsDir, LootDir, ZombieDir, ItemPrefabDir, SettingsDir }) Directory.CreateDirectory(d);
            Items.Clear();
            CreateSurvival();
            CreateItems();
            CreateLootTables();
            CreateZombies();
            CreateServerSettings();
            AssetDatabase.SaveAssets();
            Debug.Log("[DataAssetsSetup] Data assets generated.");
        }

        private static T GetOrCreate<T>(string path) where T : ScriptableObject
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a == null) { a = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(a, path); }
            return a;
        }

        #region Survival
        private static void CreateSurvival()
        {
            StatDefinition Stat(StatType t, string name, float min, float max, float start, float rate)
            {
                var s = GetOrCreate<StatDefinition>($"{StatsDir}/Stat_{t}.asset");
                s.type = t; s.displayName = name; s.min = min; s.max = max; s.start = start; s.baseRatePerGameHour = rate;
                EditorUtility.SetDirty(s);
                return s;
            }
            var stats = new[]
            {
                Stat(StatType.Health, "Health", 0, 100, 100, 0),
                Stat(StatType.Stamina, "Stamina", 0, 100, 100, 0),
                Stat(StatType.Hunger, "Food", 0, 100, 80, -2.8f),
                Stat(StatType.Thirst, "Water", 0, 100, 80, -4.2f),
                Stat(StatType.BodyTemp, "Body Temperature", 30, 42, 37, 0),
                Stat(StatType.Fatigue, "Fatigue", 0, 100, 10, 3.5f),
                Stat(StatType.BloodVolume, "Blood", 0, 100, 100, 0),
            };

            T Effect<T>(string name, StatusFlags flag, string desc) where T : StatusEffect
            {
                var e = GetOrCreate<T>($"{StatsDir}/Effect_{name}.asset");
                e.flag = flag; e.displayName = name; e.description = desc;
                EditorUtility.SetDirty(e);
                return e;
            }
            var effects = new StatusEffect[]
            {
                Effect<BleedingEffect>("Bleeding", StatusFlags.Bleeding, "Losing blood. Use a bandage or rag."),
                Effect<BloodLossEffect>("BloodLoss", StatusFlags.BloodLoss, "Low blood volume. Slower and weaker; critical levels damage health."),
                Effect<StarvingEffect>("Starving", StatusFlags.Starving, "No food left. Health drains."),
                Effect<DehydratedEffect>("Dehydrated", StatusFlags.Dehydrated, "No water left. Health drains fast."),
                Effect<ExhaustedEffect>("Exhausted", StatusFlags.Exhausted, "Severe fatigue. Reduced stamina. Find somewhere to sleep."),
                Effect<HypothermiaEffect>("Hypothermia", StatusFlags.Hypothermia, "Body temperature dangerously low."),
                Effect<HyperthermiaEffect>("Hyperthermia", StatusFlags.Hyperthermia, "Overheating. Thirst increases."),
                Effect<OverweightEffect>("Overweight", StatusFlags.Overweight, "Carrying too much. Slower, more stamina use."),
            };

            var cfg = GetOrCreate<SurvivalConfig>($"{StatsDir}/SurvivalConfig.asset");
            cfg.stats = stats;
            cfg.effects = effects;
            EditorUtility.SetDirty(cfg);
        }
        #endregion

        #region Items
        private static ItemDefinition Item(string id, string name, ItemCategory cat, float kg, int w, int h, int stack = 1, Rarity rarity = Rarity.Common, ItemTag tags = ItemTag.None, string desc = "")
        {
            var d = GetOrCreate<ItemDefinition>($"{ItemsDir}/Item_{id}.asset");
            d.id = id; d.displayName = name; d.category = cat; d.weightKg = kg; d.size = new Vector2Int(w, h);
            d.maxStack = stack; d.rarity = rarity; d.tags = tags; d.description = desc;
            d.consumable = false; d.effect = default; d.useTime = 0; d.requiredToolTags = ItemTag.None;
            d.equipSlot = EquipSlot.None; d.containerSize = Vector2Int.zero; d.carryBonusKg = 0; d.isMeleeWeapon = false;
            d.maxCharge = 0; d.chargeDrainPerSecond = 0; d.maxCondition = 100;
            d.iconColor = CategoryColor(cat);
            Items[id] = d;
            return d;
        }

        private static Color CategoryColor(ItemCategory c) => c switch
        {
            ItemCategory.Food => new Color(0.65f, 0.45f, 0.25f),
            ItemCategory.Drink => new Color(0.25f, 0.5f, 0.7f),
            ItemCategory.Medical => new Color(0.85f, 0.85f, 0.85f),
            ItemCategory.MeleeWeapon => new Color(0.35f, 0.33f, 0.32f),
            ItemCategory.Clothing => new Color(0.3f, 0.4f, 0.25f),
            ItemCategory.Backpack => new Color(0.25f, 0.3f, 0.4f),
            ItemCategory.Light => new Color(0.8f, 0.75f, 0.3f),
            ItemCategory.Material => new Color(0.55f, 0.42f, 0.28f),
            _ => new Color(0.5f, 0.5f, 0.5f)
        };

        private static void Consumable(ItemDefinition d, float time, float hunger = 0, float thirst = 0, float health = 0, float stamina = 0, int bleed = 0, float sick = 0, ItemTag tool = ItemTag.None)
        {
            d.consumable = true; d.useTime = time; d.requiredToolTags = tool;
            d.effect = new ConsumableEffect { hunger = hunger, thirst = thirst, health = health, stamina = stamina, stopsBleeding = bleed, sicknessChance = sick };
        }

        private static void Melee(ItemDefinition d, float dmg, float reach, float stamina, float cd, DamageType type, float dura, float noise, float bleed = 0)
        {
            d.isMeleeWeapon = true;
            d.melee = new MeleeStats { damage = dmg, reach = reach, staminaCost = stamina, cooldown = cd, damageType = type, durabilityLossPerHit = dura, noiseRadius = noise, bleedChance = bleed };
        }

        private static void CreateItems()
        {
            var opener = ItemTag.CanOpener;
            Consumable(Item("canned_beans", "Canned Beans", ItemCategory.Food, 0.45f, 1, 1, 1, Rarity.Common, ItemTag.Canned, "Filling. Needs a can opener or a knife."), 3f, hunger: 30, thirst: -2, tool: opener);
            Consumable(Item("canned_soup", "Canned Soup", ItemCategory.Food, 0.4f, 1, 1, 1, Rarity.Common, ItemTag.Canned, "Warm it up if you can. Needs a can opener or a knife."), 3f, hunger: 22, thirst: 10, tool: opener);
            Consumable(Item("canned_peaches", "Canned Peaches", ItemCategory.Food, 0.42f, 1, 1, 1, Rarity.Uncommon, ItemTag.Canned, "Sweet and juicy."), 3f, hunger: 18, thirst: 12, tool: opener);
            Consumable(Item("crackers", "Crackers", ItemCategory.Food, 0.2f, 1, 1, 2, Rarity.Common, ItemTag.None, "Dry but light."), 2f, hunger: 12, thirst: -4);
            Consumable(Item("chocolate_bar", "Chocolate Bar", ItemCategory.Food, 0.1f, 1, 1, 3, Rarity.Common, ItemTag.None, "Quick energy."), 1.5f, hunger: 8, stamina: 15);
            Consumable(Item("water_bottle", "Water Bottle", ItemCategory.Drink, 0.55f, 1, 2, 1, Rarity.Common, ItemTag.None, "Clean drinking water."), 3f, thirst: 40);
            Consumable(Item("dirty_water", "Bottle of Pond Water", ItemCategory.Drink, 0.55f, 1, 2, 1, Rarity.Common, ItemTag.DirtyWater, "Untreated. Could make you sick."), 3f, thirst: 35, sick: 0.35f);
            Consumable(Item("soda", "Soda Can", ItemCategory.Drink, 0.35f, 1, 1, 1, Rarity.Common, ItemTag.None, "Flat, warm, still good."), 2f, hunger: 3, thirst: 20, stamina: 10);
            Consumable(Item("bandage", "Bandage", ItemCategory.Medical, 0.05f, 1, 1, 5, Rarity.Uncommon, ItemTag.Bandage, "Stops one bleeding wound."), 4f, health: 5, bleed: 1);
            Consumable(Item("rag", "Rag", ItemCategory.Medical, 0.05f, 1, 1, 10, Rarity.Common, ItemTag.Bandage, "Improvised bandage. Slow to apply."), 6f, bleed: 1);
            Consumable(Item("painkillers", "Painkillers", ItemCategory.Medical, 0.1f, 1, 1, 4, Rarity.Uncommon, ItemTag.None, "Dulls the pain."), 1.5f, health: 10);

            var knife = Item("kitchen_knife", "Kitchen Knife", ItemCategory.MeleeWeapon, 0.25f, 1, 2, 1, Rarity.Common, ItemTag.Sharp | ItemTag.CanOpener, "Fast but short. Opens cans.");
            Melee(knife, 18, 1.4f, 6, 0.55f, DamageType.Sharp, 1.2f, 4f);
            var crowbar = Item("crowbar", "Crowbar", ItemCategory.MeleeWeapon, 2.5f, 1, 3, 1, Rarity.Uncommon, ItemTag.Blunt, "Heavy and durable. Great for forcing doors.");
            Melee(crowbar, 35, 1.8f, 14, 1.0f, DamageType.Blunt, 0.4f, 6f);
            var axe = Item("fire_axe", "Fire Axe", ItemCategory.MeleeWeapon, 3.0f, 2, 3, 1, Rarity.Rare, ItemTag.Sharp, "Devastating, but tiring to swing.");
            Melee(axe, 55, 1.9f, 20, 1.3f, DamageType.Sharp, 0.6f, 7f);
            var bat = Item("baseball_bat", "Baseball Bat", ItemCategory.MeleeWeapon, 1.0f, 1, 3, 1, Rarity.Common, ItemTag.Blunt, "Good reach.");
            Melee(bat, 28, 1.9f, 10, 0.85f, DamageType.Blunt, 0.8f, 5f);

            Item("can_opener", "Can Opener", ItemCategory.Tool, 0.1f, 1, 1, 1, Rarity.Common, ItemTag.CanOpener, "Opens canned food.");
            var lighter = Item("lighter", "Lighter", ItemCategory.Tool, 0.05f, 1, 1, 1, Rarity.Common, ItemTag.FireStarter, "Fire starting (campfires in Milestone 3).");
            lighter.maxCharge = 100;
            var flashlight = Item("flashlight", "Flashlight", ItemCategory.Light, 0.3f, 1, 2, 1, Rarity.Common, ItemTag.LightSource, "Put it on your hotbar and press F.");
            flashlight.maxCharge = 100; flashlight.chargeDrainPerSecond = 100f / (25f * 60f);
            Item("battery", "Battery", ItemCategory.Tool, 0.05f, 1, 1, 4, Rarity.Common, ItemTag.Battery, "Use to recharge the emptiest powered item.");

            var school = Item("small_backpack", "School Backpack", ItemCategory.Backpack, 0.6f, 2, 2, 1, Rarity.Common, ItemTag.None, "Small but better than pockets.");
            school.equipSlot = EquipSlot.Back; school.containerSize = new Vector2Int(4, 3); school.carryBonusKg = 5;
            var hiking = Item("hiking_backpack", "Hiking Backpack", ItemCategory.Backpack, 1.5f, 3, 3, 1, Rarity.Uncommon, ItemTag.None, "Large frame pack.");
            hiking.equipSlot = EquipSlot.Back; hiking.containerSize = new Vector2Int(6, 5); hiking.carryBonusKg = 12;
            var jacket = Item("jacket", "Work Jacket", ItemCategory.Clothing, 1.2f, 2, 2, 1, Rarity.Common, ItemTag.None, "Warm, with pockets.");
            jacket.equipSlot = EquipSlot.Torso; jacket.containerSize = new Vector2Int(3, 2); jacket.insulation = 3;
            var pants = Item("cargo_pants", "Cargo Pants", ItemCategory.Clothing, 0.8f, 2, 2, 1, Rarity.Common, ItemTag.None, "Lots of pockets.");
            pants.equipSlot = EquipSlot.Legs; pants.containerSize = new Vector2Int(4, 1); pants.insulation = 1;
            Item("sleeping_bag", "Sleeping Bag", ItemCategory.Misc, 1.8f, 2, 2, 1, Rarity.Uncommon, ItemTag.Sleepable, "Sleep anywhere that is safe.");
            Item("nails", "Nails", ItemCategory.Material, 0.01f, 1, 1, 50, Rarity.Common, ItemTag.BuildingMaterial, "Building material (Milestone 6).");
            Item("wood_plank", "Wood Plank", ItemCategory.Material, 2.0f, 1, 4, 4, Rarity.Common, ItemTag.BuildingMaterial, "Building material (Milestone 6).");

            foreach (var d in Items.Values) { d.worldPrefab = MakeItemPrefab(d); EditorUtility.SetDirty(d); }

            var db = GetOrCreate<ItemDatabase>($"{ItemsDir}/ItemDatabase.asset");
            var list = new List<ItemDefinition>(Items.Values);
            list.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            db.EditorSetItems(list);
            EditorUtility.SetDirty(db);
        }

        private static GameObject MakeItemPrefab(ItemDefinition d)
        {
            string path = $"{ItemPrefabDir}/World_{d.id}.prefab";
            var root = new GameObject($"World_{d.id}");
            var mat = WorldAssetsSetup.GetOrCreateMaterial($"M_Item_{d.category}", WorldAssetsSetup.LitShader, d.iconColor);
            PrimitiveType type = d.category switch
            {
                ItemCategory.Food => PrimitiveType.Cylinder,
                ItemCategory.Drink => PrimitiveType.Cylinder,
                ItemCategory.Light => PrimitiveType.Cylinder,
                _ => PrimitiveType.Cube
            };
            float sx = 0.1f * d.size.x, sz = 0.1f * d.size.y;
            Vector3 scale = type == PrimitiveType.Cylinder
                ? new Vector3(0.08f * d.size.x, 0.05f * d.size.y + 0.03f, 0.08f * d.size.x)
                : new Vector3(sx + 0.05f, 0.06f + 0.02f * Mathf.Min(d.size.x, d.size.y), sz + 0.05f);
            if (d.isMeleeWeapon) scale = new Vector3(0.06f, 0.06f, 0.25f * d.size.y);
            if (d.category == ItemCategory.Backpack || d.category == ItemCategory.Clothing) scale = new Vector3(0.12f * d.size.x, 0.12f * d.size.y, 0.12f * d.size.x);
            WorldAssetsSetup.Prim(type, root.transform, new Vector3(0, scale.y * (type == PrimitiveType.Cylinder ? 1f : 0.5f), 0), scale, mat);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        public static ItemDefinition GetItem(string id)
        {
            if (Items.TryGetValue(id, out var d)) return d;
            return AssetDatabase.LoadAssetAtPath<ItemDefinition>($"{ItemsDir}/Item_{id}.asset");
        }
        #endregion

        #region Loot
        private static LootEntry E(string id, float weight, int min = 1, int max = 1) => new LootEntry
        {
            item = GetItem(id), weight = weight, count = new Vector2Int(min, max), condition = new Vector2(0.35f, 1f), charge = new Vector2(0.1f, 0.9f)
        };

        private static void Table(string name, int minRolls, int maxRolls, float empty, params LootEntry[] entries)
        {
            var t = GetOrCreate<LootTable>($"{LootDir}/Loot_{name}.asset");
            t.rolls = new Vector2Int(minRolls, maxRolls); t.emptyChance = empty; t.entries = entries;
            EditorUtility.SetDirty(t);
        }

        private static void CreateLootTables()
        {
            Table("House_Kitchen", 1, 3, 0.25f, E("canned_beans", 10), E("canned_soup", 8), E("canned_peaches", 5), E("crackers", 8, 1, 2), E("soda", 6),
                E("water_bottle", 6), E("kitchen_knife", 4), E("can_opener", 5), E("lighter", 3), E("battery", 3, 1, 2), E("chocolate_bar", 4));
            Table("House_Bedroom", 1, 2, 0.35f, E("jacket", 5), E("cargo_pants", 5), E("small_backpack", 3), E("hiking_backpack", 0.8f), E("flashlight", 3),
                E("battery", 4, 1, 2), E("painkillers", 3), E("baseball_bat", 1.5f), E("sleeping_bag", 1.5f));
            Table("House_Bathroom", 1, 2, 0.3f, E("bandage", 6, 1, 2), E("rag", 8, 1, 3), E("painkillers", 6));
            Table("Store_Shelf", 2, 4, 0.3f, E("canned_beans", 10), E("canned_soup", 10), E("canned_peaches", 8), E("crackers", 10, 1, 2), E("chocolate_bar", 10, 1, 3),
                E("soda", 10), E("water_bottle", 10), E("battery", 6, 1, 3), E("lighter", 4), E("can_opener", 3));
            Table("Store_Counter", 1, 2, 0.3f, E("battery", 6, 1, 2), E("lighter", 6), E("chocolate_bar", 6), E("painkillers", 3), E("flashlight", 2));
            Table("Garage_Toolbox", 1, 2, 0.3f, E("crowbar", 4), E("nails", 8, 10, 40), E("can_opener", 1), E("battery", 3), E("flashlight", 3), E("fire_axe", 0.6f));
            Table("Garage_Shelf", 1, 3, 0.3f, E("wood_plank", 6, 1, 3), E("nails", 6, 5, 25), E("baseball_bat", 2), E("sleeping_bag", 1), E("jacket", 1), E("dirty_water", 1));
            Table("Generic_Trash", 0, 1, 0.6f, E("rag", 6), E("dirty_water", 2), E("crackers", 2), E("soda", 2));
            CreateM2LootTables();
        }

        /// <summary>M2 room/building loot tables (existing items only; M3+ extends them).</summary>
        public static void CreateM2LootTables()
        {
            System.IO.Directory.CreateDirectory(LootDir);
            Table("Apartment_Kitchen", 1, 2, 0.35f, E("canned_beans", 8), E("canned_soup", 8), E("crackers", 8), E("soda", 6), E("water_bottle", 5), E("can_opener", 4), E("kitchen_knife", 3), E("lighter", 2));
            Table("Office_Desk", 0, 2, 0.45f, E("battery", 6, 1, 2), E("chocolate_bar", 5), E("painkillers", 4), E("lighter", 3), E("flashlight", 2), E("soda", 3), E("rag", 2));
            Table("Warehouse_Shelf", 1, 3, 0.35f, E("wood_plank", 8, 1, 4), E("nails", 8, 10, 40), E("canned_beans", 4, 1, 3), E("water_bottle", 4, 1, 2), E("crowbar", 2), E("sleeping_bag", 1.5f), E("hiking_backpack", 0.6f));
            Table("Pharmacy_Shelf", 1, 3, 0.25f, E("bandage", 10, 1, 3), E("painkillers", 10, 1, 2), E("rag", 4, 1, 2), E("water_bottle", 3), E("chocolate_bar", 2));
            Table("Hardware_Shelf", 1, 3, 0.3f, E("nails", 10, 10, 50), E("wood_plank", 6, 1, 4), E("crowbar", 4), E("fire_axe", 2), E("flashlight", 4), E("battery", 6, 1, 4), E("can_opener", 2), E("lighter", 3));
            Table("Restaurant_Kitchen", 1, 3, 0.3f, E("canned_beans", 8, 1, 3), E("canned_soup", 8, 1, 3), E("canned_peaches", 6, 1, 2), E("kitchen_knife", 5), E("water_bottle", 5), E("soda", 4, 1, 3), E("can_opener", 3));
            Table("Farm_Barn", 0, 2, 0.4f, E("wood_plank", 6, 1, 3), E("nails", 5, 5, 25), E("fire_axe", 1.5f), E("dirty_water", 4), E("rag", 4), E("sleeping_bag", 1), E("jacket", 1.5f));
            Table("Cabin_Shelf", 1, 2, 0.35f, E("canned_beans", 6), E("lighter", 5), E("flashlight", 4), E("battery", 4, 1, 2), E("sleeping_bag", 3), E("fire_axe", 1.5f), E("jacket", 2), E("water_bottle", 3));
            Table("Industrial_Toolbox", 1, 2, 0.35f, E("crowbar", 5), E("nails", 6, 10, 40), E("battery", 4, 1, 2), E("flashlight", 4), E("fire_axe", 1), E("rag", 4), E("jacket", 1));
            CreateA13LootTables();
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// A13 building-catalog tables. Only the current items exist, so each table leans on the closest themes;
        /// M3+ (medical, books, keys, guns, seeds…) extends the entries – table names are the stable contract.
        /// </summary>
        public static void CreateA13LootTables()
        {
            Table("Clothing_Rack", 1, 3, 0.3f, E("jacket", 10), E("cargo_pants", 10), E("small_backpack", 4), E("hiking_backpack", 1.5f), E("rag", 3, 1, 2));
            Table("Bar_Counter", 1, 2, 0.35f, E("soda", 10, 1, 3), E("water_bottle", 4), E("crackers", 5), E("lighter", 6), E("rag", 4), E("baseball_bat", 1.5f));
            Table("Bank_Teller", 0, 2, 0.45f, E("battery", 4), E("lighter", 2), E("painkillers", 2), E("flashlight", 2), E("chocolate_bar", 3));
            Table("Bank_Vault", 2, 4, 0.05f, E("hiking_backpack", 4), E("flashlight", 5), E("battery", 6, 2, 4), E("painkillers", 4, 1, 2), E("bandage", 4, 1, 2), E("fire_axe", 1.5f));
            Table("Motel_Room", 0, 2, 0.4f, E("soda", 5), E("crackers", 5), E("chocolate_bar", 4), E("rag", 5), E("painkillers", 3), E("lighter", 3), E("small_backpack", 1.5f), E("jacket", 2));
            Table("Hotel_Room", 0, 2, 0.4f, E("water_bottle", 5), E("chocolate_bar", 5), E("painkillers", 3), E("battery", 3), E("small_backpack", 2), E("jacket", 2), E("cargo_pants", 2));
            Table("School_Classroom", 0, 2, 0.45f, E("small_backpack", 6), E("crackers", 4), E("chocolate_bar", 4), E("soda", 3), E("battery", 2), E("rag", 2));
            Table("School_Gym", 1, 2, 0.35f, E("baseball_bat", 6), E("water_bottle", 5), E("small_backpack", 3), E("jacket", 2), E("bandage", 2));
            Table("Library_Stacks", 0, 2, 0.5f, E("flashlight", 3), E("battery", 3), E("lighter", 2), E("rag", 3), E("chocolate_bar", 2));
            Table("Clinic_Shelf", 1, 3, 0.2f, E("bandage", 10, 1, 3), E("painkillers", 10, 1, 3), E("rag", 5, 1, 3), E("water_bottle", 3));
            Table("Police_Office", 1, 2, 0.35f, E("flashlight", 6), E("battery", 6, 1, 3), E("baseball_bat", 2), E("crowbar", 2), E("bandage", 3), E("chocolate_bar", 3), E("soda", 2));
            Table("Police_Armory", 2, 3, 0.05f, E("crowbar", 5), E("fire_axe", 3), E("flashlight", 6), E("battery", 6, 2, 4), E("bandage", 5, 1, 3), E("hiking_backpack", 2));
            Table("Fire_Station", 1, 3, 0.25f, E("fire_axe", 6), E("crowbar", 5), E("flashlight", 5), E("bandage", 5, 1, 3), E("jacket", 4), E("water_bottle", 4));
            Table("Church", 0, 2, 0.5f, E("lighter", 5), E("water_bottle", 4), E("canned_soup", 3), E("rag", 3), E("bandage", 2));
            Table("PostOffice_Sorting", 0, 2, 0.45f, E("small_backpack", 3), E("battery", 3), E("lighter", 2), E("chocolate_bar", 3), E("rag", 2));
            Table("Daycare", 0, 2, 0.45f, E("crackers", 6), E("chocolate_bar", 5), E("water_bottle", 4), E("bandage", 3), E("small_backpack", 3));
            Table("Mechanic_Bay", 1, 3, 0.25f, E("crowbar", 5), E("nails", 4, 10, 30), E("battery", 6, 1, 3), E("flashlight", 3), E("rag", 6, 1, 3), E("jacket", 2));
            Table("Cold_Storage", 1, 3, 0.3f, E("canned_beans", 8, 1, 4), E("canned_soup", 8, 1, 4), E("canned_peaches", 6, 1, 3), E("water_bottle", 6, 1, 3), E("soda", 4, 1, 4));
            Table("Storage_Depot", 1, 3, 0.35f, E("wood_plank", 6, 1, 4), E("nails", 6, 10, 40), E("sleeping_bag", 2), E("hiking_backpack", 1), E("water_bottle", 3, 1, 2), E("canned_beans", 3, 1, 2));
            Table("Campground", 0, 2, 0.4f, E("sleeping_bag", 4), E("lighter", 5), E("canned_beans", 5), E("water_bottle", 5), E("flashlight", 3), E("hiking_backpack", 1.5f), E("dirty_water", 3));
            Table("Ranger_Station", 1, 2, 0.3f, E("flashlight", 5), E("battery", 5, 1, 3), E("fire_axe", 3), E("bandage", 4, 1, 2), E("hiking_backpack", 2), E("sleeping_bag", 2), E("lighter", 3));
            Table("Hunting_Lodge", 1, 2, 0.3f, E("fire_axe", 3), E("kitchen_knife", 4), E("lighter", 4), E("sleeping_bag", 3), E("jacket", 3), E("canned_beans", 4), E("hiking_backpack", 1.5f));
            Table("Stable", 0, 2, 0.45f, E("rag", 5), E("dirty_water", 4), E("wood_plank", 3), E("nails", 3, 5, 20), E("jacket", 1.5f));
            Table("Greenhouse", 0, 1, 0.5f, E("dirty_water", 5), E("rag", 3), E("water_bottle", 2), E("kitchen_knife", 1));
            Table("Farm_Stand", 0, 2, 0.45f, E("canned_peaches", 6), E("water_bottle", 4), E("soda", 4), E("crackers", 3));
            Table("Gas_Station", 1, 3, 0.25f, E("soda", 8, 1, 3), E("chocolate_bar", 8, 1, 3), E("crackers", 6), E("water_bottle", 6), E("battery", 5, 1, 2), E("lighter", 5), E("flashlight", 2));
            Table("TownHall_Office", 0, 2, 0.45f, E("battery", 4), E("flashlight", 3), E("chocolate_bar", 3), E("painkillers", 2), E("lighter", 2));
            Table("Mansion_Study", 1, 2, 0.35f, E("flashlight", 4), E("battery", 4, 1, 2), E("painkillers", 3), E("hiking_backpack", 1.5f), E("lighter", 3), E("chocolate_bar", 3));
        }

        public static LootTable GetLoot(string name) => AssetDatabase.LoadAssetAtPath<LootTable>($"{LootDir}/Loot_{name}.asset");
        #endregion

        #region Zombies & settings
        private static void CreateZombies()
        {
            var sh = GetOrCreate<ZombieDefinition>($"{ZombieDir}/Zombie_Shambler.asset");
            sh.id = "shambler"; sh.displayName = "Shambler"; sh.maxHealth = 100; sh.wanderSpeed = 0.7f; sh.investigateSpeed = 1.1f; sh.chaseSpeed = 3.0f;
            sh.sightRange = 30; sh.fieldOfView = 120; sh.hearingMultiplier = 1f; sh.attackDamage = 12; sh.attackCooldown = 1.5f; sh.bleedChance = 0.3f;
            sh.placeholderColor = new Color(0.36f, 0.45f, 0.32f);
            EditorUtility.SetDirty(sh);
            var rn = GetOrCreate<ZombieDefinition>($"{ZombieDir}/Zombie_Runner.asset");
            rn.id = "runner"; rn.displayName = "Runner"; rn.maxHealth = 70; rn.wanderSpeed = 1.0f; rn.investigateSpeed = 2.2f; rn.chaseSpeed = 6.0f;
            rn.sightRange = 38; rn.fieldOfView = 140; rn.hearingMultiplier = 1.3f; rn.attackDamage = 9; rn.attackCooldown = 1.0f; rn.bleedChance = 0.35f;
            rn.placeholderColor = new Color(0.55f, 0.3f, 0.28f);
            EditorUtility.SetDirty(rn);
        }

        private static void CreateServerSettings()
        {
            var s = GetOrCreate<ServerSettings>($"{SettingsDir}/ServerSettings.asset");
            EditorUtility.SetDirty(s);
        }
        #endregion
    }
}
