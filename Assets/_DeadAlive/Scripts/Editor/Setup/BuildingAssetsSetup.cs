using System.Collections.Generic;
using System.IO;
using DeadAlive.Gameplay.Interaction;
using DeadAlive.Gameplay.Loot;
using DeadAlive.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

namespace DeadAlive.EditorTools
{
    /// <summary>
    /// Generates everything the runtime building generator needs: socket prefabs (door, loot containers, bed),
    /// room types, the first wave of building archetypes, the BuildingKit and the BuildingLibrary.
    /// Re-runnable: assets are updated in place (GUIDs preserved).
    /// </summary>
    public static class BuildingAssetsSetup
    {
        public const string Root = WorldAssetsSetup.Root;
        public const string DataDir = Root + "/Data/World/Buildings";
        public const string ArchetypeDir = DataDir + "/Archetypes";
        public const string RoomDir = DataDir + "/Rooms";
        public const string SocketDir = Root + "/Prefabs/Sockets";
        public static string KitPath => DataDir + "/BuildingKit.asset";
        public static string LibraryPath => DataDir + "/BuildingLibrary.asset";

        private static Material _furniture, _metal, _door;

        /// <summary>World gen inputs (hydrology, roads, density, names) + building kit/library in one step.</summary>
        [MenuItem("Dead Alive/Setup/Generate All M2 Assets")]
        public static void GenerateAllM2()
        {
            WorldAssetsSetup.GenerateM2Assets();
            ForestAssetsSetup.Generate();
            Generate();
            Debug.Log("[Setup] All M2 assets generated. Regenerate scenes with Dead Alive/Setup if the World scene was rebuilt.");
        }

        [MenuItem("Dead Alive/Setup/Generate Building Assets")]
        public static void Generate()
        {
            foreach (var d in new[] { DataDir, ArchetypeDir, RoomDir, SocketDir }) Directory.CreateDirectory(d);
            DataAssetsSetup.CreateM2LootTables();

            var mats = new Material[GreyboxMeshKit.SlotCount];
            mats[GreyboxMeshKit.MatWall] = WorldAssetsSetup.GetOrCreateMaterial("M_BuildingWall", WorldAssetsSetup.LitShader, new Color(0.62f, 0.58f, 0.5f));
            mats[GreyboxMeshKit.MatFloor] = WorldAssetsSetup.GetOrCreateMaterial("M_BuildingFloor", WorldAssetsSetup.LitShader, new Color(0.36f, 0.27f, 0.2f));
            mats[GreyboxMeshKit.MatRoof] = WorldAssetsSetup.GetOrCreateMaterial("M_BuildingRoof", WorldAssetsSetup.LitShader, new Color(0.22f, 0.2f, 0.2f));
            mats[GreyboxMeshKit.MatTrim] = WorldAssetsSetup.GetOrCreateMaterial("M_BuildingTrim", WorldAssetsSetup.LitShader, new Color(0.3f, 0.29f, 0.27f));
            mats[GreyboxMeshKit.MatGlass] = WorldAssetsSetup.GetOrCreateMaterial("M_WindowGlass", WorldAssetsSetup.LitShader, new Color(0.12f, 0.15f, 0.17f));
            mats[GreyboxMeshKit.MatGlass].SetFloat("_Smoothness", 0.9f);
            mats[GreyboxMeshKit.MatFurniture] = _furniture = WorldAssetsSetup.GetOrCreateMaterial("M_Furniture", WorldAssetsSetup.LitShader, new Color(0.5f, 0.42f, 0.32f));
            mats[GreyboxMeshKit.MatMetal] = _metal = WorldAssetsSetup.GetOrCreateMaterial("M_MetalShelf", WorldAssetsSetup.LitShader, new Color(0.45f, 0.47f, 0.5f));
            _door = WorldAssetsSetup.GetOrCreateMaterial("M_Door", WorldAssetsSetup.LitShader, new Color(0.42f, 0.28f, 0.17f));

            var kit = WorldAssetsSetup.GetOrCreate<BuildingKit>(KitPath);
            kit.materials = mats;
            kit.door = CreateDoorPrefab(kit.doorWidth, kit.doorHeight);
            kit.lockedDoor = CreateDoorPrefab(kit.doorWidth, kit.doorHeight, true);
            var sockets = CreateSockets();
            sockets.AddRange(CreateSocketsA13());
            kit.sockets = sockets.ToArray();
            EditorUtility.SetDirty(kit);

            var rooms = CreateRoomTypes();
            CreateRoomTypesA13(rooms);
            var archetypes = CreateArchetypes(rooms);
            archetypes.AddRange(CreateArchetypesA13(rooms));

            var lib = WorldAssetsSetup.GetOrCreate<BuildingLibrary>(LibraryPath);
            lib.kit = kit;
            lib.archetypes = archetypes.ToArray();
            EditorUtility.SetDirty(lib);
            AssetDatabase.SaveAssets();
            Debug.Log($"[BuildingAssetsSetup] Kit with {kit.sockets.Length} sockets, {rooms.Count} room types, {archetypes.Count} archetypes.");
        }

        #region A13 data (in progress – see plan "A13 status")
        // TODO A13.2: new container/prop sockets (clothing rack, bar counter, safe, teller counter, hotel dresser,
        // school desk, gym locker, bookshelf, med cabinet, gun cabinet, fire locker, mail sorter, toy chest,
        // cold shelf, camp cooler, ranger desk, tack box, planter bench, stand crate, police desk, church cabinet;
        // props pew/altar/bunk/rack/stall/plant table/lift) wired to the A13 loot tables in DataAssetsSetup.
        private static List<SocketEntry> CreateSocketsA13() => new List<SocketEntry>();

        // TODO A13.2: room types Clothing, Bar, Vault (locked), Teller, MotelRoom, HotelRoom, Studio, Classroom, Gym,
        // LibraryStacks, Clinic, ExamRoom, PoliceOffice, Armory (locked), Cell, FireBay, Chapel, MailRoom, Playroom,
        // ColdRoom, DepotFloor, CampRoom, RangerOffice, Stable, Greenhouse, StandFloor, Study, ServiceBay, PharmacyBackRoom (locked).
        private static void CreateRoomTypesA13(Dictionary<string, RoomType> rooms) { }

        // TODO A13.2: second-wave + interim civic archetypes (see plan) using the A13 generator features.
        private static List<BuildingArchetype> CreateArchetypesA13(Dictionary<string, RoomType> rooms) => new List<BuildingArchetype>();
        #endregion

        #region Socket prefabs
        private static GameObject SavePrefab(GameObject go, string name)
        {
            string path = $"{SocketDir}/{name}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab;
        }

        private static GameObject CreateDoorPrefab(float width, float height, bool locked = false)
        {
            int interact = LayerMask.NameToLayer("Interactable");
            string name = locked ? "Door_Locked" : "Door_Single";
            var root = new GameObject(name) { layer = interact };
            var hinge = new GameObject("Hinge") { layer = interact };
            hinge.transform.SetParent(root.transform, false);
            hinge.transform.localPosition = new Vector3(-width * 0.5f, 0, 0);
            var leaf = GameObject.CreatePrimitive(PrimitiveType.Cube);
            leaf.name = "Leaf"; leaf.layer = interact;
            leaf.transform.SetParent(hinge.transform, false);
            leaf.transform.localPosition = new Vector3(width * 0.5f - 0.02f, (height - 0.02f) * 0.5f, 0);
            leaf.transform.localScale = new Vector3(width - 0.06f, height - 0.04f, 0.06f);
            leaf.GetComponent<Renderer>().sharedMaterial = _door;
            var obstacle = leaf.AddComponent<NavMeshObstacle>();
            obstacle.carving = true; obstacle.carveOnlyStationary = false;
            obstacle.shape = NavMeshObstacleShape.Box; obstacle.size = Vector3.one; obstacle.center = Vector3.zero;
            var door = root.AddComponent<Door>();
            PrefabSetup.Set(door, "_hinge", hinge.transform);
            PrefabSetup.Set(door, "_obstacle", obstacle);
            if (locked)
            {
                PrefabSetup.Set(door, "_lockedChance", 1f);
                leaf.GetComponent<Renderer>().sharedMaterial = _metal;
            }
            return SavePrefab(root, name);
        }

        /// <summary>Loot container socket: root at floor level, box body with the LootContainer (front faces +Z).</summary>
        private static SocketEntry Container(string id, string label, Vector3 size, Vector2Int grid, string table, bool metal = false)
        {
            var root = new GameObject(id);
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = label;
            body.layer = LayerMask.NameToLayer("Interactable");
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
            body.transform.localScale = size;
            body.GetComponent<Renderer>().sharedMaterial = metal ? _metal : _furniture;
            var lc = body.AddComponent<LootContainer>();
            var loot = DataAssetsSetup.GetLoot(table);
            if (loot == null) Debug.LogWarning($"[BuildingAssetsSetup] Missing loot table {table} for {id}.");
            lc.Configure(label, grid, loot);
            EditorUtility.SetDirty(lc);
            return new SocketEntry { id = id, prefab = SavePrefab(root, id), size = size };
        }

        private static SocketEntry Bed()
        {
            var size = new Vector3(1.4f, 0.5f, 2.0f);
            var root = new GameObject("Bed");
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Bed";
            body.layer = LayerMask.NameToLayer("Interactable");
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
            body.transform.localScale = size;
            body.GetComponent<Renderer>().sharedMaterial = _furniture;
            body.AddComponent<SleepSpot>();
            return new SocketEntry { id = "Bed", prefab = SavePrefab(root, "Bed"), size = size };
        }

        private static SocketEntry Prop(string id, Vector3 size, bool metal = false) =>
            new SocketEntry { id = id, size = size, propSlot = metal ? GreyboxMeshKit.MatMetal : GreyboxMeshKit.MatFurniture };

        private static List<SocketEntry> CreateSockets() => new List<SocketEntry>
        {
            // Loot containers
            Container("Container_KitchenCabinet", "Kitchen Cabinet", new Vector3(2.0f, 0.9f, 0.6f), new Vector2Int(4, 3), "House_Kitchen"),
            Container("Container_Fridge", "Fridge", new Vector3(0.7f, 1.8f, 0.7f), new Vector2Int(3, 4), "House_Kitchen"),
            Container("Container_Wardrobe", "Wardrobe", new Vector3(1.4f, 1.9f, 0.6f), new Vector2Int(5, 4), "House_Bedroom"),
            Container("Container_Dresser", "Dresser", new Vector3(1.2f, 0.9f, 0.5f), new Vector2Int(4, 2), "House_Bedroom"),
            Container("Container_BathroomCabinet", "Bathroom Cabinet", new Vector3(0.8f, 0.8f, 0.4f), new Vector2Int(3, 2), "House_Bathroom"),
            Container("Container_TrashCan", "Trash Can", new Vector3(0.6f, 1.0f, 0.6f), new Vector2Int(3, 3), "Generic_Trash", true),
            Container("Container_ApartmentKitchen", "Kitchenette", new Vector3(1.8f, 0.9f, 0.6f), new Vector2Int(4, 3), "Apartment_Kitchen"),
            Container("Container_StoreShelf", "Shelf", new Vector3(3.0f, 1.6f, 0.7f), new Vector2Int(6, 4), "Store_Shelf", true),
            Container("Container_Counter", "Counter", new Vector3(2.4f, 1.0f, 0.8f), new Vector2Int(4, 3), "Store_Counter"),
            Container("Container_DrinksFridge", "Drinks Fridge", new Vector3(2.0f, 2.0f, 0.7f), new Vector2Int(4, 5), "Store_Shelf", true),
            Container("Container_Toolbox", "Toolbox", new Vector3(0.9f, 1.0f, 0.6f), new Vector2Int(4, 3), "Garage_Toolbox", true),
            Container("Container_Workbench", "Workbench", new Vector3(2.4f, 0.95f, 0.8f), new Vector2Int(5, 3), "Garage_Toolbox"),
            Container("Container_GarageShelf", "Shelf", new Vector3(2.4f, 2.0f, 0.6f), new Vector2Int(5, 4), "Garage_Shelf", true),
            Container("Container_Desk", "Desk", new Vector3(1.6f, 0.75f, 0.8f), new Vector2Int(4, 2), "Office_Desk"),
            Container("Container_FilingCabinet", "Filing Cabinet", new Vector3(0.5f, 1.3f, 0.6f), new Vector2Int(3, 3), "Office_Desk", true),
            Container("Container_WarehouseRack", "Pallet Rack", new Vector3(4.0f, 3.0f, 1.0f), new Vector2Int(8, 4), "Warehouse_Shelf", true),
            Container("Container_PharmacyShelf", "Pharmacy Shelf", new Vector3(2.4f, 1.8f, 0.5f), new Vector2Int(5, 4), "Pharmacy_Shelf", true),
            Container("Container_HardwareShelf", "Hardware Shelf", new Vector3(3.0f, 1.8f, 0.7f), new Vector2Int(6, 4), "Hardware_Shelf", true),
            Container("Container_DinerKitchen", "Kitchen Line", new Vector3(2.4f, 0.9f, 0.7f), new Vector2Int(5, 3), "Restaurant_Kitchen", true),
            Container("Container_BarnCrate", "Crate", new Vector3(1.2f, 0.9f, 1.0f), new Vector2Int(4, 4), "Farm_Barn"),
            Container("Container_CabinShelf", "Shelf", new Vector3(1.2f, 1.6f, 0.4f), new Vector2Int(4, 3), "Cabin_Shelf"),
            Container("Container_Locker", "Locker", new Vector3(0.6f, 1.9f, 0.5f), new Vector2Int(3, 5), "Industrial_Toolbox", true),
            Bed(),
            // Greybox props (no gameplay)
            Prop("Prop_Table", new Vector3(1.4f, 0.75f, 0.9f)),
            Prop("Prop_Couch", new Vector3(2.2f, 0.8f, 0.9f)),
            Prop("Prop_TV", new Vector3(1.2f, 0.6f, 0.5f)),
            Prop("Prop_Stove", new Vector3(0.7f, 0.9f, 0.7f), true),
            Prop("Prop_Toilet", new Vector3(0.5f, 0.8f, 0.7f), true),
            Prop("Prop_Bathtub", new Vector3(0.8f, 0.6f, 1.7f), true),
            Prop("Prop_Booth", new Vector3(2.0f, 1.0f, 1.2f)),
            Prop("Prop_Pallet", new Vector3(1.2f, 0.3f, 1.2f)),
            Prop("Prop_Crates", new Vector3(1.5f, 1.2f, 1.2f)),
            Prop("Prop_HayBale", new Vector3(1.2f, 0.8f, 0.8f)),
            Prop("Prop_Machine", new Vector3(2.0f, 1.6f, 1.5f), true),
            Prop("Prop_Checkout", new Vector3(2.0f, 1.0f, 0.8f)),
        };
        #endregion

        #region Room types
        private static FurnitureRule R(string id, int min, int max, bool wall = true) => new FurnitureRule { socketId = id, count = new Vector2Int(min, max), againstWall = wall };

        private static RoomType Room(string id, params FurnitureRule[] rules)
        {
            var r = WorldAssetsSetup.GetOrCreate<RoomType>($"{RoomDir}/Room_{id}.asset");
            r.id = id; r.furniture = rules;
            EditorUtility.SetDirty(r);
            return r;
        }

        private static Dictionary<string, RoomType> CreateRoomTypes()
        {
            var list = new[]
            {
                Room("Kitchen", R("Container_KitchenCabinet", 1, 2), R("Container_Fridge", 1, 1), R("Prop_Stove", 1, 1), R("Prop_Table", 0, 1, false), R("Container_TrashCan", 0, 1)),
                Room("Kitchenette", R("Container_ApartmentKitchen", 1, 1), R("Container_Fridge", 1, 1), R("Prop_Stove", 1, 1), R("Prop_Table", 0, 1, false)),
                Room("Living", R("Prop_Couch", 1, 1), R("Prop_TV", 0, 1), R("Prop_Table", 0, 1, false)),
                Room("Bedroom", R("Bed", 1, 2), R("Container_Wardrobe", 1, 1), R("Container_Dresser", 0, 1)),
                Room("Bathroom", R("Container_BathroomCabinet", 1, 1), R("Prop_Toilet", 1, 1), R("Prop_Bathtub", 0, 1)),
                Room("Hallway"),
                Room("Storage", R("Container_GarageShelf", 1, 2), R("Prop_Crates", 0, 1, false)),
                Room("ShopFloor", R("Container_StoreShelf", 2, 4, false), R("Container_DrinksFridge", 1, 1), R("Container_Counter", 1, 1), R("Prop_Checkout", 0, 1, false)),
                Room("Stockroom", R("Container_GarageShelf", 1, 3), R("Prop_Crates", 1, 2, false), R("Container_TrashCan", 0, 1)),
                Room("Office", R("Container_Desk", 1, 2, false), R("Container_FilingCabinet", 1, 2)),
                Room("WarehouseFloor", R("Container_WarehouseRack", 2, 5), R("Prop_Pallet", 2, 4, false), R("Prop_Crates", 1, 3, false)),
                Room("Workshop", R("Container_Workbench", 1, 2), R("Container_Toolbox", 1, 1), R("Container_Locker", 0, 2), R("Prop_Machine", 0, 1, false)),
                Room("Barn", R("Container_BarnCrate", 1, 3), R("Prop_HayBale", 2, 5, false)),
                Room("Pharmacy", R("Container_PharmacyShelf", 2, 4), R("Container_Counter", 1, 1)),
                Room("Hardware", R("Container_HardwareShelf", 2, 4, false), R("Container_Counter", 1, 1)),
                Room("Restaurant", R("Prop_Booth", 2, 4), R("Prop_Table", 1, 3, false)),
                Room("ProKitchen", R("Container_DinerKitchen", 1, 2), R("Container_Fridge", 1, 1), R("Prop_Stove", 1, 2)),
                Room("Garage", R("Container_Workbench", 0, 1), R("Container_Toolbox", 1, 1), R("Container_GarageShelf", 1, 1)),
                Room("Cabin", R("Bed", 1, 1), R("Container_CabinShelf", 1, 2), R("Prop_Stove", 1, 1), R("Prop_Table", 0, 1, false)),
                Room("Utility", R("Container_Locker", 0, 1), R("Container_Toolbox", 0, 1)),
                Room("Lobby"),
            };
            var dict = new Dictionary<string, RoomType>();
            foreach (var r in list) dict[r.id] = r;
            return dict;
        }
        #endregion

        #region Archetypes
        private static RoomSpec S(Dictionary<string, RoomType> rooms, string id, float weight, int floor = 0, bool required = true) =>
            new RoomSpec { type = rooms[id], weight = weight, floor = floor, required = required, minArea = 4f };

        private static BuildingArchetype A(string id, BuildingZone zones, Vector2 w, Vector2 d, Vector2Int floors, RoofStyle roof, float zombies, float spawn,
            RoomSpec[] program, float floorHeight = 2.9f, bool openPlan = false, bool wide = false, bool parapet = false, float windows = 2f, float backDoor = 0.6f, Color[] colors = null,
            System.Action<BuildingArchetype> extra = null)
        {
            var arch = ACore(id, zones, w, d, floors, roof, zombies, spawn, program, floorHeight, openPlan, wide, parapet, windows, backDoor, colors);
            // A13 fields: reset to defaults so re-running setup never leaves stale values, then apply overrides.
            arch.shape = FootprintShape.Rect; arch.layout = LayoutStyle.Rooms; arch.moduleRoom = null; arch.moduleWidth = 4f;
            arch.wingDepthRange = new Vector2(6f, 9f); arch.wingWidthFraction = 0.4f; arch.wideDoorCount = 1;
            arch.trusses = arch.porch = arch.balconies = arch.fireEscape = arch.fence = false;
            arch.outfit = ZombieOutfit.Civilian;
            extra?.Invoke(arch);
            EditorUtility.SetDirty(arch);
            return arch;
        }

        private static BuildingArchetype ACore(string id, BuildingZone zones, Vector2 w, Vector2 d, Vector2Int floors, RoofStyle roof, float zombies, float spawn,
            RoomSpec[] program, float floorHeight, bool openPlan, bool wide, bool parapet, float windows, float backDoor, Color[] colors)
        {
            var a = WorldAssetsSetup.GetOrCreate<BuildingArchetype>($"{ArchetypeDir}/Arch_{id}.asset");
            a.id = id; a.zones = zones; a.widthRange = w; a.depthRange = d; a.floors = floors; a.roof = roof;
            a.zombieWeight = zombies; a.spawnWeight = spawn; a.program = program; a.floorHeight = floorHeight;
            a.openPlan = openPlan; a.wideFrontDoor = wide; a.parapet = parapet; a.windowDensity = windows; a.backDoorChance = backDoor;
            if (colors != null) a.wallColors = colors;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static List<BuildingArchetype> CreateArchetypes(Dictionary<string, RoomType> r)
        {
            var houseColors = new[] { new Color(0.78f, 0.74f, 0.66f), new Color(0.62f, 0.66f, 0.7f), new Color(0.72f, 0.6f, 0.5f), new Color(0.6f, 0.65f, 0.55f), new Color(0.82f, 0.8f, 0.76f) };
            var brick = new[] { new Color(0.55f, 0.35f, 0.3f), new Color(0.62f, 0.45f, 0.38f), new Color(0.7f, 0.68f, 0.62f) };
            var metal = new[] { new Color(0.52f, 0.55f, 0.57f), new Color(0.45f, 0.5f, 0.45f), new Color(0.6f, 0.58f, 0.5f) };
            var barn = new[] { new Color(0.55f, 0.22f, 0.18f), new Color(0.5f, 0.42f, 0.33f) };
            const BuildingZone Res = BuildingZone.Residential;
            return new List<BuildingArchetype>
            {
                // Residential
                A("Res_SmallHouse", Res | BuildingZone.Outskirts, new Vector2(9f, 11f), new Vector2(8f, 9f), new Vector2Int(1, 1), RoofStyle.Gable, 3f, 4f,
                    new[] { S(r, "Living", 4f), S(r, "Kitchen", 3f), S(r, "Bedroom", 3f), S(r, "Bathroom", 1.2f) }, colors: houseColors),
                A("Res_MediumHouse", Res, new Vector2(11f, 14f), new Vector2(9f, 11f), new Vector2Int(1, 1), RoofStyle.Gable, 4f, 3f,
                    new[] { S(r, "Living", 4f), S(r, "Kitchen", 3f), S(r, "Bedroom", 3f), S(r, "Bedroom", 2.5f), S(r, "Bathroom", 1.2f) }, colors: houseColors),
                A("Res_TwoStoryHouse", Res, new Vector2(10f, 13f), new Vector2(9.4f, 11f), new Vector2Int(2, 2), RoofStyle.Gable, 4f, 2.5f,
                    new[] { S(r, "Living", 4f), S(r, "Kitchen", 3f), S(r, "Bathroom", 1f), S(r, "Bedroom", 3f, 1), S(r, "Bedroom", 3f, 1), S(r, "Bathroom", 1f, 1) }, colors: houseColors),
                A("Res_Bungalow", Res, new Vector2(13f, 16f), new Vector2(8f, 10f), new Vector2Int(1, 1), RoofStyle.Gable, 4f, 2f,
                    new[] { S(r, "Living", 5f), S(r, "Kitchen", 3f), S(r, "Bedroom", 3f), S(r, "Bedroom", 3f), S(r, "Bathroom", 1f) }, colors: houseColors),
                A("Res_Duplex", Res, new Vector2(14f, 18f), new Vector2(9.4f, 11f), new Vector2Int(2, 2), RoofStyle.Gable, 5f, 1.5f,
                    new[] { S(r, "Living", 4f), S(r, "Living", 4f), S(r, "Kitchen", 3f), S(r, "Kitchen", 3f), S(r, "Bedroom", 3f, 1), S(r, "Bedroom", 3f, 1), S(r, "Bedroom", 3f, 1), S(r, "Bathroom", 1f, 1), S(r, "Bathroom", 1f, 1) }, colors: houseColors),
                A("Res_RowHouse", Res | BuildingZone.Apartment, new Vector2(7.8f, 8.6f), new Vector2(10f, 12f), new Vector2Int(2, 2), RoofStyle.Gable, 3f, 1.5f,
                    new[] { S(r, "Living", 4f), S(r, "Kitchen", 3f), S(r, "Bedroom", 3f, 1), S(r, "Bedroom", 2.5f, 1), S(r, "Bathroom", 1f, 1) }, colors: brick, backDoor: 0.9f),
                A("Res_ApartmentBlock", BuildingZone.Apartment, new Vector2(16f, 22f), new Vector2(11f, 14f), new Vector2Int(2, 4), RoofStyle.Flat, 10f, 2f,
                    new[] { S(r, "Lobby", 3f), S(r, "Storage", 1.5f), S(r, "Kitchenette", 3f), S(r, "Living", 3f), S(r, "Bathroom", 1f),
                            S(r, "Kitchenette", 2.5f, 1), S(r, "Living", 3f, 1), S(r, "Bedroom", 3f, 1), S(r, "Kitchenette", 2.5f, 1), S(r, "Bedroom", 3f, 1), S(r, "Bathroom", 1f, 1), S(r, "Bathroom", 1f, 1) },
                    parapet: true, windows: 3f, backDoor: 0.8f, colors: brick),
                A("Res_MobileHome", BuildingZone.Outskirts, new Vector2(12f, 14f), new Vector2(4.6f, 5.2f), new Vector2Int(1, 1), RoofStyle.Flat, 2f, 1.5f,
                    new[] { S(r, "Living", 3f), S(r, "Kitchen", 2f), S(r, "Bedroom", 2.5f), S(r, "Bathroom", 1f) }, floorHeight: 2.6f, backDoor: 0.3f, colors: metal),
                A("Rem_Cabin", BuildingZone.Remote, new Vector2(6f, 8f), new Vector2(5f, 7f), new Vector2Int(1, 1), RoofStyle.Gable, 1f, 3f,
                    new[] { S(r, "Cabin", 1f) }, backDoor: 0.2f, colors: new[] { new Color(0.45f, 0.32f, 0.22f), new Color(0.5f, 0.38f, 0.26f) }),
                // Commercial
                A("Com_ConvenienceStore", BuildingZone.Commercial, new Vector2(12f, 16f), new Vector2(10f, 14f), new Vector2Int(1, 1), RoofStyle.Flat, 6f, 1.5f,
                    new[] { S(r, "ShopFloor", 6f), S(r, "Stockroom", 2f), S(r, "Office", 1f), S(r, "Bathroom", 0.6f) }, floorHeight: 3.4f, parapet: true, windows: 3f, backDoor: 1f, colors: brick),
                A("Com_Supermarket", BuildingZone.Commercial, new Vector2(20f, 24f), new Vector2(16f, 20f), new Vector2Int(1, 1), RoofStyle.Flat, 10f, 0.6f,
                    new[] { S(r, "ShopFloor", 10f), S(r, "Stockroom", 3f), S(r, "Office", 1f), S(r, "Bathroom", 0.5f) }, floorHeight: 4.2f, parapet: true, windows: 2.5f, backDoor: 1f, colors: metal),
                A("Com_Hardware", BuildingZone.Commercial | BuildingZone.Outskirts, new Vector2(14f, 18f), new Vector2(12f, 16f), new Vector2Int(1, 1), RoofStyle.Flat, 6f, 0.8f,
                    new[] { S(r, "Hardware", 6f), S(r, "Stockroom", 2f), S(r, "Office", 1f) }, floorHeight: 3.6f, parapet: true, backDoor: 1f, colors: metal),
                A("Com_Pharmacy", BuildingZone.Commercial, new Vector2(10f, 14f), new Vector2(10f, 12f), new Vector2Int(1, 1), RoofStyle.Flat, 5f, 0.8f,
                    new[] { S(r, "Pharmacy", 5f), S(r, "Stockroom", 1.5f), S(r, "Office", 1f), S(r, "Bathroom", 0.5f) }, floorHeight: 3.4f, parapet: true, backDoor: 1f, colors: brick),
                A("Com_Diner", BuildingZone.Commercial | BuildingZone.Outskirts, new Vector2(12f, 16f), new Vector2(10f, 12f), new Vector2Int(1, 1), RoofStyle.Flat, 5f, 0.8f,
                    new[] { S(r, "Restaurant", 5f), S(r, "ProKitchen", 2.5f), S(r, "Bathroom", 0.8f), S(r, "Storage", 1f) }, floorHeight: 3.2f, parapet: true, windows: 3f, backDoor: 1f, colors: houseColors),
                A("Com_Office", BuildingZone.Commercial, new Vector2(14f, 20f), new Vector2(12f, 16f), new Vector2Int(2, 3), RoofStyle.Flat, 8f, 1f,
                    new[] { S(r, "Lobby", 2f), S(r, "Office", 2f), S(r, "Office", 2f), S(r, "Office", 2f), S(r, "Office", 2f, 1), S(r, "Office", 2f, 1), S(r, "Office", 2f, 1), S(r, "Office", 2f, 1), S(r, "Bathroom", 0.8f, 1) },
                    floorHeight: 3.3f, parapet: true, windows: 3.5f, backDoor: 0.8f, colors: new[] { new Color(0.6f, 0.62f, 0.64f), new Color(0.7f, 0.68f, 0.62f) }),
                // Industrial
                A("Ind_Warehouse", BuildingZone.Industrial, new Vector2(24f, 36f), new Vector2(18f, 26f), new Vector2Int(1, 1), RoofStyle.Flat, 6f, 2f,
                    new[] { S(r, "WarehouseFloor", 10f), S(r, "Office", 1f), S(r, "Bathroom", 0.4f) }, floorHeight: 6f, openPlan: true, wide: true, windows: 0.8f, backDoor: 1f, colors: metal),
                A("Ind_FactoryHall", BuildingZone.Industrial, new Vector2(28f, 38f), new Vector2(22f, 30f), new Vector2Int(1, 1), RoofStyle.Flat, 8f, 1.5f,
                    new[] { S(r, "WarehouseFloor", 8f), S(r, "Workshop", 3f), S(r, "Office", 1f), S(r, "Utility", 1f) }, floorHeight: 7f, openPlan: true, wide: true, parapet: true, windows: 1.2f, backDoor: 1f, colors: metal),
                // Farm
                A("Farm_Farmhouse", BuildingZone.Farm, new Vector2(11f, 14f), new Vector2(9.4f, 11f), new Vector2Int(1, 2), RoofStyle.Gable, 3f, 4f,
                    new[] { S(r, "Living", 4f), S(r, "Kitchen", 3f), S(r, "Bathroom", 1f), S(r, "Storage", 1.5f), S(r, "Bedroom", 3f, 1), S(r, "Bedroom", 3f, 1) }, colors: houseColors),
                A("Farm_Barn", BuildingZone.Farm, new Vector2(12f, 18f), new Vector2(10f, 14f), new Vector2Int(1, 1), RoofStyle.Gable, 2f, 3f,
                    new[] { S(r, "Barn", 10f), S(r, "Storage", 1f) }, floorHeight: 5f, openPlan: true, wide: true, windows: 0.6f, backDoor: 0.5f, colors: barn),
                A("Farm_MachineShed", BuildingZone.Farm | BuildingZone.Outskirts | BuildingZone.Industrial, new Vector2(10f, 14f), new Vector2(8f, 10f), new Vector2Int(1, 1), RoofStyle.Flat, 1f, 2f,
                    new[] { S(r, "Garage", 5f), S(r, "Storage", 1f) }, floorHeight: 4.5f, openPlan: true, wide: true, windows: 0.5f, backDoor: 0.3f, colors: metal),
            };
        }
        #endregion
    }
}
