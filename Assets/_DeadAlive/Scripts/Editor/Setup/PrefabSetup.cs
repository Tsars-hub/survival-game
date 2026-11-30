using System.Collections.Generic;
using System.IO;
using DeadAlive.Gameplay.AI;
using DeadAlive.Gameplay.Combat;
using DeadAlive.Gameplay.Interaction;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Items;
using DeadAlive.Gameplay.Loot;
using DeadAlive.Gameplay.Player;
using DeadAlive.Gameplay.Survival;
using DeadAlive.World;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

namespace DeadAlive.EditorTools
{
    /// <summary>Generates the M1 placeholder prefabs. Re-runnable: overwrites prefabs in place (GUIDs preserved).</summary>
    public static class PrefabSetup
    {
        public const string Root = WorldAssetsSetup.Root;
        public const string PlayerDir = Root + "/Prefabs/Player";
        public const string ZombieDir = Root + "/Prefabs/Zombies";
        public const string SystemsDir = Root + "/Prefabs/Systems";
        public const string BuildingDir = Root + "/Prefabs/Buildings";
        public const string InteractDir = Root + "/Prefabs/Interactables";

        public static string PlayerPath => PlayerDir + "/Player.prefab";
        public static string CorpsePath => PlayerDir + "/PlayerCorpse.prefab";
        public static string ZombiePath => ZombieDir + "/Zombie.prefab";
        public static string WorldItemPath => SystemsDir + "/WorldItem.prefab";
        public static string NetworkPrefabsPath => SystemsDir + "/NetworkPrefabs.asset";
        public static string CatalogPath => Root + "/Data/Buildings/BuildingCatalog.asset";

        [MenuItem("Dead Alive/Setup/Generate Prefabs")]
        public static void Generate()
        {
            foreach (var d in new[] { PlayerDir, ZombieDir, SystemsDir, BuildingDir, InteractDir, Root + "/Data/Buildings" }) Directory.CreateDirectory(d);
            var player = CreatePlayer();
            var corpse = CreateCorpse();
            var zombie = CreateZombie();
            var worldItem = CreateWorldItem();
            var worldSystems = CreateWorldSystems();
            CreateBuildings();
            CreateNetworkPrefabList(player, corpse, zombie, worldItem, worldSystems);
            AssetDatabase.SaveAssets();
            Debug.Log("[PrefabSetup] Prefabs generated.");
        }

        #region Helpers
        public static void Set(Object target, string field, object value)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty(field);
            if (p == null) { Debug.LogError($"[PrefabSetup] Field '{field}' not found on {target.GetType().Name}"); return; }
            switch (value)
            {
                case Object o: p.objectReferenceValue = o; break;
                case float f: p.floatValue = f; break;
                case int i: p.intValue = i; break;
                case bool b: p.boolValue = b; break;
                case string s: p.stringValue = s; break;
                case Vector2Int v2: p.vector2IntValue = v2; break;
                case LayerMask lm: p.intValue = lm.value; break;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        public static void SetArray(Object target, string field, Object[] values)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty(field);
            p.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform) SetLayerRecursive(t.gameObject, layer);
        }

        private static GameObject Child(Transform parent, string name, Vector3 pos)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            return g;
        }

        private static GameObject Save(GameObject root, string path)
        {
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static LayerMask Mask(params string[] layers) => LayerMask.GetMask(layers);
        #endregion

        #region Player
        private static GameObject CreatePlayer()
        {
            var root = new GameObject("Player");
            root.AddComponent<NetworkObject>();
            var nt = root.AddComponent<NetworkTransform>();
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
            nt.SyncRotAngleX = false; nt.SyncRotAngleZ = false;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            nt.Interpolate = true;

            var cc = root.AddComponent<CharacterController>();
            cc.height = 1.8f; cc.radius = 0.35f; cc.center = new Vector3(0, 0.9f, 0); cc.stepOffset = 0.4f; cc.slopeLimit = 50f; cc.skinWidth = 0.04f;

            var bodyMat = WorldAssetsSetup.GetOrCreateMaterial("M_Player", WorldAssetsSetup.LitShader, new Color(0.25f, 0.3f, 0.38f));
            var body = Child(root.transform, "Body", Vector3.zero);
            var bodyR = WorldAssetsSetup.Prim(PrimitiveType.Capsule, body.transform, new Vector3(0, 0.9f, 0), new Vector3(0.7f, 0.9f, 0.7f), bodyMat);
            var headR = WorldAssetsSetup.Prim(PrimitiveType.Cube, body.transform, new Vector3(0, 1.62f, 0.2f), new Vector3(0.3f, 0.12f, 0.2f), bodyMat);

            var pivot = Child(root.transform, "CameraPivot", new Vector3(0, 1.65f, 0));
            var weaponRoot = Child(pivot.transform, "WeaponRoot", new Vector3(0.28f, -0.28f, 0.45f));
            var lightGo = Child(pivot.transform, "Flashlight", new Vector3(0.15f, -0.1f, 0.1f));
            var spot = lightGo.AddComponent<Light>();
            spot.type = LightType.Spot; spot.range = 32f; spot.spotAngle = 55f; spot.innerSpotAngle = 25f; spot.intensity = 9f;
            spot.color = new Color(1f, 0.95f, 0.85f); spot.shadows = LightShadows.Soft; spot.enabled = false;

            var fp = Child(root.transform, "FirstPersonCamera", new Vector3(0, 1.65f, 0));
            var fpCam = fp.AddComponent<Unity.Cinemachine.CinemachineCamera>();
            fpCam.Follow = pivot.transform;
            fp.AddComponent<Unity.Cinemachine.CinemachineHardLockToTarget>();
            fp.AddComponent<Unity.Cinemachine.CinemachineRotateWithFollowTarget>();
            fpCam.Lens.NearClipPlane = 0.05f;
            fp.SetActive(false);

            var tp = Child(root.transform, "ThirdPersonCamera", new Vector3(0, 2f, -3f));
            var tpCam = tp.AddComponent<Unity.Cinemachine.CinemachineCamera>();
            tpCam.Follow = pivot.transform;
            var tpf = tp.AddComponent<Unity.Cinemachine.CinemachineThirdPersonFollow>();
            tpf.CameraDistance = 3.2f; tpf.ShoulderOffset = new Vector3(0.55f, 0.15f, 0f); tpf.VerticalArmLength = 0.2f; tpf.Damping = new Vector3(0.1f, 0.2f, 0.2f);
            tpf.AvoidObstacles.Enabled = true;
            tpf.AvoidObstacles.CollisionFilter = Mask("Default", "Terrain", "Building");
            tpf.AvoidObstacles.CameraRadius = 0.2f;
            tp.SetActive(false);

            var input = root.AddComponent<PlayerInputHandler>();
            var stats = root.AddComponent<SurvivalStats>();
            var motor = root.AddComponent<PlayerMotor>();
            var rig = root.AddComponent<PlayerCameraRig>();
            var character = root.AddComponent<PlayerCharacter>();
            var inventory = root.AddComponent<PlayerInventory>();
            var interactor = root.AddComponent<PlayerInteractor>();
            var combat = root.AddComponent<PlayerCombat>();
            var flashlight = root.AddComponent<PlayerFlashlight>();

            Set(stats, "_config", AssetDatabase.LoadAssetAtPath<SurvivalConfig>(Root + "/Data/Stats/SurvivalConfig.asset"));
            Set(motor, "_cameraPivot", pivot.transform);
            Set(motor, "_input", input);
            Set(motor, "_stats", stats);
            Set(rig, "_input", input);
            Set(rig, "_firstPersonCamera", fpCam);
            Set(rig, "_thirdPersonCamera", tpCam);
            SetArray(rig, "_bodyRenderers", new Object[] { bodyR, headR });
            Set(character, "_motor", motor);
            Set(character, "_stats", stats);
            Set(character, "_input", input);
            Set(character, "_cameraRig", rig);
            Set(character, "_bodyVisual", body);
            Set(inventory, "_player", character);
            Set(inventory, "_stats", stats);
            SetArray(inventory, "_starterKit", new Object[] { DataAssetsSetup.GetItem("rag"), DataAssetsSetup.GetItem("flashlight"), DataAssetsSetup.GetItem("water_bottle"), DataAssetsSetup.GetItem("chocolate_bar") });
            Set(interactor, "_player", character);
            Set(interactor, "_input", input);
            Set(combat, "_player", character);
            Set(combat, "_inventory", inventory);
            Set(combat, "_weaponVisualRoot", weaponRoot.transform);
            Set(flashlight, "_light", spot);
            Set(flashlight, "_input", input);
            Set(flashlight, "_inventory", inventory);

            SetLayerRecursive(root, LayerMask.NameToLayer("Player"));
            return Save(root, PlayerPath);
        }

        private static GameObject CreateCorpse()
        {
            var root = new GameObject("PlayerCorpse");
            root.AddComponent<NetworkObject>();
            var mat = WorldAssetsSetup.GetOrCreateMaterial("M_Corpse", WorldAssetsSetup.LitShader, new Color(0.22f, 0.24f, 0.28f));
            var r = WorldAssetsSetup.Prim(PrimitiveType.Capsule, root.transform, new Vector3(0, 0.3f, 0), new Vector3(0.6f, 0.9f, 0.6f), mat);
            r.transform.localRotation = Quaternion.Euler(90, 0, 0);
            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0, 0.3f, 0); col.size = new Vector3(0.7f, 0.5f, 1.8f);
            root.AddComponent<PlayerCorpse>();
            SetLayerRecursive(root, LayerMask.NameToLayer("Interactable"));
            return Save(root, CorpsePath);
        }
        #endregion

        #region Zombie
        private static GameObject CreateZombie()
        {
            var root = new GameObject("Zombie");
            root.AddComponent<NetworkObject>();
            var nt = root.AddComponent<NetworkTransform>();
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
            nt.SyncRotAngleX = false; nt.SyncRotAngleZ = false;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            var agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.35f; agent.height = 1.8f; agent.speed = 1f; agent.acceleration = 10f; agent.angularSpeed = 240f;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;
            var col = root.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0, 0.9f, 0); col.height = 1.8f; col.radius = 0.35f;

            var mat = WorldAssetsSetup.GetOrCreateMaterial("M_Zombie", WorldAssetsSetup.LitShader, new Color(0.36f, 0.45f, 0.32f));
            var visual = Child(root.transform, "Visual", Vector3.zero);
            var body = WorldAssetsSetup.Prim(PrimitiveType.Capsule, visual.transform, new Vector3(0, 0.9f, 0), new Vector3(0.65f, 0.9f, 0.65f), mat);
            var armMat = WorldAssetsSetup.GetOrCreateMaterial("M_ZombieArms", WorldAssetsSetup.LitShader, new Color(0.3f, 0.36f, 0.27f));
            WorldAssetsSetup.Prim(PrimitiveType.Cube, visual.transform, new Vector3(-0.25f, 1.35f, 0.35f), new Vector3(0.12f, 0.12f, 0.6f), armMat);
            WorldAssetsSetup.Prim(PrimitiveType.Cube, visual.transform, new Vector3(0.25f, 1.35f, 0.35f), new Vector3(0.12f, 0.12f, 0.6f), armMat);
            var eye = Child(root.transform, "Eye", new Vector3(0, 1.6f, 0.1f));

            var z = root.AddComponent<Zombie>();
            Set(z, "_eye", eye.transform);
            Set(z, "_visual", visual.transform);
            Set(z, "_bodyRenderer", body);
            SetArray(z, "_definitions", new Object[]
            {
                AssetDatabase.LoadAssetAtPath<ZombieDefinition>(Root + "/Data/Zombies/Zombie_Shambler.asset"),
                AssetDatabase.LoadAssetAtPath<ZombieDefinition>(Root + "/Data/Zombies/Zombie_Runner.asset")
            });
            Set(z, "_sightBlockers", Mask("Default", "Terrain", "Building", "Interactable"));
            SetLayerRecursive(root, LayerMask.NameToLayer("Zombie"));
            return Save(root, ZombiePath);
        }
        #endregion

        #region World item
        private static GameObject CreateWorldItem()
        {
            var root = new GameObject("WorldItem");
            root.AddComponent<NetworkObject>();
            var nt = root.AddComponent<NetworkTransform>();
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = 0.5f; rb.interpolation = RigidbodyInterpolation.Interpolate; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.linearDamping = 0.2f; rb.angularDamping = 0.5f;
            var col = root.AddComponent<BoxCollider>();
            col.size = new Vector3(0.25f, 0.15f, 0.25f); col.center = new Vector3(0, 0.075f, 0);
            var visualRoot = Child(root.transform, "VisualRoot", Vector3.zero);
            var wi = root.AddComponent<WorldItem>();
            Set(wi, "_visualRoot", visualRoot.transform);
            Set(wi, "_collider", col);
            SetLayerRecursive(root, LayerMask.NameToLayer("WorldItem"));
            return Save(root, WorldItemPath);
        }
        #endregion

        #region World systems
        public static string WorldSystemsPath => SystemsDir + "/WorldNetworkSystems.prefab";

        private static GameObject CreateWorldSystems()
        {
            var root = new GameObject("WorldNetworkSystems");
            root.AddComponent<NetworkObject>();
            root.AddComponent<WorldState>();
            root.AddComponent<TimeOfDayManager>();
            root.AddComponent<WorldObjectStates>();
            return Save(root, WorldSystemsPath);
        }
        #endregion

        #region Network prefab list
        private static void CreateNetworkPrefabList(params GameObject[] prefabs)
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
            if (list == null) { list = ScriptableObject.CreateInstance<NetworkPrefabsList>(); AssetDatabase.CreateAsset(list, NetworkPrefabsPath); }
            var existing = new List<NetworkPrefab>(list.PrefabList);
            foreach (var p in existing) list.Remove(p);
            foreach (var p in prefabs) list.Add(new NetworkPrefab { Prefab = p });
            EditorUtility.SetDirty(list);
        }
        #endregion

        #region Buildings
        private struct Opening { public float offset, width, height, sill; public bool door; }

        private class Builder
        {
            public readonly GameObject Root;
            private readonly Material _wall, _floor, _roof, _door, _furniture, _metal;
            private readonly int _buildingLayer, _interactLayer;
            public const float T = 0.2f;

            public Builder(string name)
            {
                Root = new GameObject(name);
                _wall = WorldAssetsSetup.GetOrCreateMaterial("M_BuildingWall", WorldAssetsSetup.LitShader, new Color(0.62f, 0.58f, 0.5f));
                _floor = WorldAssetsSetup.GetOrCreateMaterial("M_BuildingFloor", WorldAssetsSetup.LitShader, new Color(0.36f, 0.27f, 0.2f));
                _roof = WorldAssetsSetup.GetOrCreateMaterial("M_BuildingRoof", WorldAssetsSetup.LitShader, new Color(0.22f, 0.2f, 0.2f));
                _door = WorldAssetsSetup.GetOrCreateMaterial("M_Door", WorldAssetsSetup.LitShader, new Color(0.42f, 0.28f, 0.17f));
                _furniture = WorldAssetsSetup.GetOrCreateMaterial("M_Furniture", WorldAssetsSetup.LitShader, new Color(0.5f, 0.42f, 0.32f));
                _metal = WorldAssetsSetup.GetOrCreateMaterial("M_MetalShelf", WorldAssetsSetup.LitShader, new Color(0.45f, 0.47f, 0.5f));
                _buildingLayer = LayerMask.NameToLayer("Building");
                _interactLayer = LayerMask.NameToLayer("Interactable");
            }

            public GameObject Box(string name, Vector3 center, Vector3 size, Material m = null, Transform parent = null)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.name = name;
                g.transform.SetParent(parent != null ? parent : Root.transform, false);
                g.transform.localPosition = center;
                g.transform.localScale = size;
                g.GetComponent<Renderer>().sharedMaterial = m != null ? m : _wall;
                g.layer = _buildingLayer;
                g.isStatic = false;
                return g;
            }

            /// <summary>Wall from a to b (local XZ) on floor level y0 with openings measured from a.</summary>
            public void Wall(Vector2 a, Vector2 b, float y0, float height, params Opening[] openings)
            {
                var dir = (b - a);
                float len = dir.magnitude;
                dir /= len;
                var list = new List<Opening>(openings);
                list.Sort((o1, o2) => o1.offset.CompareTo(o2.offset));
                float cursor = 0f;
                float yaw = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
                var rot = Quaternion.Euler(0, yaw, 0);
                void Segment(float from, float to, float bottom, float top)
                {
                    if (to - from < 0.01f || top - bottom < 0.01f) return;
                    var mid = a + dir * ((from + to) * 0.5f);
                    var g = Box("Wall", new Vector3(mid.x, y0 + (bottom + top) * 0.5f, mid.y), new Vector3(T, top - bottom, to - from));
                    g.transform.localRotation = rot;
                }
                foreach (var o in list)
                {
                    float s = o.offset - o.width * 0.5f, e = o.offset + o.width * 0.5f;
                    Segment(cursor, s, 0, height);
                    Segment(s, e, o.sill + o.height, height);
                    if (o.sill > 0) Segment(s, e, 0, o.sill);
                    if (o.door)
                    {
                        var c = a + dir * o.offset;
                        AddDoor(new Vector3(c.x, y0, c.y), yaw, o.width, o.height);
                    }
                    else if (o.sill > 0)
                    {
                        // Window glass placeholder (thin, dark, blocks movement).
                        var c = a + dir * o.offset;
                        var glass = Box("Window", new Vector3(c.x, y0 + o.sill + o.height * 0.5f, c.y), new Vector3(0.04f, o.height, o.width), _roof);
                        glass.transform.localRotation = rot;
                    }
                    cursor = e;
                }
                Segment(cursor, len, 0, height);
            }

            private void AddDoor(Vector3 bottomCenter, float wallYaw, float width, float height)
            {
                var doorRoot = new GameObject("Door");
                doorRoot.transform.SetParent(Root.transform, false);
                doorRoot.transform.localPosition = bottomCenter;
                doorRoot.transform.localRotation = Quaternion.Euler(0, wallYaw + 90f, 0); // local X runs along the wall
                doorRoot.layer = _interactLayer;
                var hinge = new GameObject("Hinge");
                hinge.transform.SetParent(doorRoot.transform, false);
                hinge.transform.localPosition = new Vector3(-width * 0.5f, 0, 0);
                hinge.layer = _interactLayer;
                var leaf = Box("Leaf", new Vector3(width * 0.5f - 0.02f, (height - 0.02f) * 0.5f, 0), new Vector3(width - 0.06f, height - 0.04f, 0.06f), _door, hinge.transform);
                leaf.layer = _interactLayer;
                var obstacle = leaf.AddComponent<NavMeshObstacle>();
                obstacle.carving = true; obstacle.carveOnlyStationary = false;
                obstacle.shape = NavMeshObstacleShape.Box; obstacle.size = Vector3.one; obstacle.center = Vector3.zero;
                var door = doorRoot.AddComponent<Door>();
                Set(door, "_hinge", hinge.transform);
                Set(door, "_obstacle", obstacle);
            }

            public void Floor(Vector3 center, Vector3 size) => Box("Floor", center, size, _floor);
            public void Roof(Vector3 center, Vector3 size) => Box("Roof", center, size, _roof);

            public void Container(string label, Vector3 pos, Vector3 size, Vector2Int grid, string table, float yaw = 0f, bool metal = false)
            {
                var g = Box(label, pos + Vector3.up * size.y * 0.5f, size, metal ? _metal : _furniture);
                g.transform.localRotation = Quaternion.Euler(0, yaw, 0);
                var lc = g.AddComponent<LootContainer>();
                lc.Configure(label, grid, DataAssetsSetup.GetLoot(table));
                EditorUtility.SetDirty(lc);
            }

            public void Bed(Vector3 pos, float yaw)
            {
                var g = Box("Bed", pos + Vector3.up * 0.25f, new Vector3(1.4f, 0.5f, 2.0f), _furniture);
                g.transform.localRotation = Quaternion.Euler(0, yaw, 0);
                g.AddComponent<SleepSpot>();
            }

            public void Prop(string name, Vector3 pos, Vector3 size, float yaw = 0f)
            {
                var g = Box(name, pos + Vector3.up * size.y * 0.5f, size, _furniture);
                g.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            }

            public void Ramp(Vector3 bottom, Vector3 top, float width)
            {
                var mid = (bottom + top) * 0.5f;
                var d = top - bottom;
                float len = d.magnitude;
                var g = Box("Stairs", mid, new Vector3(width, 0.15f, len), _floor);
                g.transform.localRotation = Quaternion.LookRotation(d.normalized, Vector3.up);
            }
        }

        private static Opening Door(float offset, float width = 1.0f) => new Opening { offset = offset, width = width, height = 2.1f, door = true };
        private static Opening Gap(float offset, float width, float height = 2.2f) => new Opening { offset = offset, width = width, height = height };
        private static Opening Window(float offset, float width = 1.2f) => new Opening { offset = offset, width = width, height = 1.1f, sill = 0.9f };

        private static void CreateBuildings()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<BuildingCatalog>(CatalogPath);
            if (catalog == null) { catalog = ScriptableObject.CreateInstance<BuildingCatalog>(); AssetDatabase.CreateAsset(catalog, CatalogPath); }
            catalog.buildings = new[]
            {
                new BuildingEntry { id = "House_Small", prefab = HouseSmall(), weight = 0.6f, zombieWeight = 3, footprint = new Vector2(12.2f, 8f),
                    zones = BuildingZone.Residential | BuildingZone.Farm | BuildingZone.Remote | BuildingZone.Outskirts },
                new BuildingEntry { id = "House_TwoStory", prefab = HouseTwoStory(), weight = 0.4f, zombieWeight = 4, footprint = new Vector2(14.2f, 9f),
                    zones = BuildingZone.Residential | BuildingZone.Farm },
                new BuildingEntry { id = "ConvenienceStore", prefab = Store(), weight = 0.5f, zombieWeight = 6, footprint = new Vector2(14f, 15f),
                    zones = BuildingZone.Commercial },
                new BuildingEntry { id = "Garage", prefab = Garage(), weight = 1f, zombieWeight = 3, footprint = new Vector2(9f, 9f),
                    zones = BuildingZone.Outskirts | BuildingZone.Industrial | BuildingZone.Farm | BuildingZone.Commercial },
            };
            EditorUtility.SetDirty(catalog);

            var settings = AssetDatabase.LoadAssetAtPath<WorldGenSettings>(WorldAssetsSetup.SettingsDir + "/WorldGenSettings.asset");
            if (settings != null) EditorUtility.SetDirty(settings);
        }

        // Building convention: origin at ground center, front (+Z) faces the street.
        private static GameObject HouseSmall()
        {
            const float w = 10f, d = 8f, h = 2.8f, hw = w / 2, hd = d / 2;
            var b = new Builder("House_Small");
            b.Floor(new Vector3(0, 0.05f, 0), new Vector3(w, 0.3f, d));
            b.Wall(new Vector2(-hw, hd), new Vector2(hw, hd), 0.2f, h, Window(2f), Door(5f), Window(8f));         // front
            b.Wall(new Vector2(hw, -hd), new Vector2(-hw, -hd), 0.2f, h, Door(3f), Window(7f));                  // back
            b.Wall(new Vector2(-hw, -hd), new Vector2(-hw, hd), 0.2f, h, Window(2f), Window(6f));               // left
            b.Wall(new Vector2(hw, hd), new Vector2(hw, -hd), 0.2f, h, Window(2f), Window(6f));                 // right
            b.Wall(new Vector2(-hw + 0.1f, 0), new Vector2(hw - 0.1f, 0), 0.2f, h, Door(3f), Door(7.5f));        // interior split
            b.Wall(new Vector2(1.5f, -0.1f), new Vector2(1.5f, -hd + 0.1f), 0.2f, h);                            // bedroom | bathroom
            b.Roof(new Vector3(0, 0.2f + h + 0.1f, 0), new Vector3(w + 0.6f, 0.2f, d + 0.6f));
            // Kitchen / living (front)
            b.Container("Kitchen Cabinet", new Vector3(-4.3f, 0.2f, 2.5f), new Vector3(0.6f, 0.9f, 2.0f), new Vector2Int(4, 3), "House_Kitchen");
            b.Container("Fridge", new Vector3(-4.3f, 0.2f, 0.8f), new Vector3(0.7f, 1.8f, 0.7f), new Vector2Int(3, 4), "House_Kitchen");
            b.Prop("Table", new Vector3(-1.5f, 0.2f, 2f), new Vector3(1.4f, 0.75f, 0.9f));
            b.Prop("Couch", new Vector3(3f, 0.2f, 2.6f), new Vector3(2.2f, 0.8f, 0.9f));
            // Bedroom (back-left)
            b.Bed(new Vector3(-3.5f, 0.2f, -2.8f), 90f);
            b.Container("Wardrobe", new Vector3(-0.6f, 0.2f, -3.5f), new Vector3(1.4f, 1.9f, 0.6f), new Vector2Int(5, 4), "House_Bedroom");
            b.Container("Dresser", new Vector3(-4.4f, 0.2f, -0.8f), new Vector3(0.5f, 0.9f, 1.2f), new Vector2Int(4, 2), "House_Bedroom");
            // Bathroom (back-right)
            b.Container("Bathroom Cabinet", new Vector3(4.6f, 0.2f, -1.2f), new Vector3(0.4f, 0.8f, 0.8f), new Vector2Int(3, 2), "House_Bathroom");
            // Outside
            b.Container("Trash Can", new Vector3(5.8f, 0f, 3f), new Vector3(0.6f, 1.0f, 0.6f), new Vector2Int(3, 3), "Generic_Trash", 0, true);
            return Save(b.Root, BuildingDir + "/House_Small.prefab");
        }

        private static GameObject HouseTwoStory()
        {
            const float w = 12f, d = 9f, h = 2.8f, hw = w / 2, hd = d / 2, f2 = 0.2f + h + 0.2f;
            var b = new Builder("House_TwoStory");
            b.Floor(new Vector3(0, 0.05f, 0), new Vector3(w, 0.3f, d));
            // Ground floor
            b.Wall(new Vector2(-hw, hd), new Vector2(hw, hd), 0.2f, h, Window(2f), Door(6f), Window(10f));
            b.Wall(new Vector2(hw, -hd), new Vector2(-hw, -hd), 0.2f, h, Window(3f), Door(8f));
            b.Wall(new Vector2(-hw, -hd), new Vector2(-hw, hd), 0.2f, h, Window(4.5f));
            b.Wall(new Vector2(hw, hd), new Vector2(hw, -hd), 0.2f, h, Window(4.5f));
            b.Wall(new Vector2(-hw + 0.1f, -0.5f), new Vector2(2f, -0.5f), 0.2f, h, Door(4f));
            // Second floor slab with a stair opening along the right wall (x 3.5..5.9, z -4..1)
            b.Floor(new Vector3(-1.25f, f2 - 0.1f, 0), new Vector3(9.5f, 0.2f, d));
            b.Floor(new Vector3(4.75f, f2 - 0.1f, 2.85f), new Vector3(2.5f, 0.2f, 3.3f));
            b.Ramp(new Vector3(4.75f, 0.2f, -4.2f), new Vector3(4.75f, f2, 1.1f), 2.2f);
            // Second floor walls
            b.Wall(new Vector2(-hw, hd), new Vector2(hw, hd), f2, h, Window(3f), Window(9f));
            b.Wall(new Vector2(hw, -hd), new Vector2(-hw, -hd), f2, h, Window(4f), Window(9f));
            b.Wall(new Vector2(-hw, -hd), new Vector2(-hw, hd), f2, h, Window(4.5f));
            b.Wall(new Vector2(hw, hd), new Vector2(hw, -hd), f2, h, Window(6.5f));
            b.Wall(new Vector2(-hw + 0.1f, 0), new Vector2(3.4f, 0), f2, h, Door(2.5f), Door(7f));
            b.Roof(new Vector3(0, f2 + h + 0.1f, 0), new Vector3(w + 0.6f, 0.2f, d + 0.6f));
            // Ground floor furniture
            b.Container("Kitchen Cabinet", new Vector3(-5.3f, 0.2f, 3f), new Vector3(0.6f, 0.9f, 2.4f), new Vector2Int(5, 3), "House_Kitchen");
            b.Container("Fridge", new Vector3(-5.3f, 0.2f, 1f), new Vector3(0.7f, 1.8f, 0.7f), new Vector2Int(3, 4), "House_Kitchen");
            b.Container("Pantry", new Vector3(-3.5f, 0.2f, -3.9f), new Vector3(1.2f, 1.9f, 0.6f), new Vector2Int(4, 4), "House_Kitchen");
            b.Container("Bathroom Cabinet", new Vector3(-0.2f, 0.2f, -4f), new Vector3(0.8f, 0.8f, 0.4f), new Vector2Int(3, 2), "House_Bathroom");
            b.Prop("Couch", new Vector3(0.5f, 0.2f, 3.6f), new Vector3(2.4f, 0.8f, 0.9f));
            // Upstairs bedrooms
            b.Bed(new Vector3(-4f, f2, 2.8f), 90f);
            b.Container("Wardrobe", new Vector3(-1f, f2, 4f), new Vector3(1.4f, 1.9f, 0.6f), new Vector2Int(5, 4), "House_Bedroom");
            b.Bed(new Vector3(-4f, f2, -2.8f), 90f);
            b.Container("Dresser", new Vector3(-1f, f2, -4f), new Vector3(1.2f, 0.9f, 0.5f), new Vector2Int(4, 2), "House_Bedroom");
            b.Container("Closet", new Vector3(2f, f2, -4f), new Vector3(1.2f, 1.9f, 0.6f), new Vector2Int(4, 4), "House_Bedroom");
            b.Container("Trash Can", new Vector3(6.8f, 0f, 3f), new Vector3(0.6f, 1.0f, 0.6f), new Vector2Int(3, 3), "Generic_Trash", 0, true);
            return Save(b.Root, BuildingDir + "/House_TwoStory.prefab");
        }

        private static GameObject Store()
        {
            const float w = 14f, d = 11f, h = 3.4f, hw = w / 2, hd = d / 2;
            var b = new Builder("ConvenienceStore");
            b.Floor(new Vector3(0, 0.05f, 0), new Vector3(w, 0.3f, d));
            b.Wall(new Vector2(-hw, hd), new Vector2(hw, hd), 0.2f, h, Window(2.5f, 3f), Door(7f, 1.8f), Window(11.5f, 3f));
            b.Wall(new Vector2(hw, -hd), new Vector2(-hw, -hd), 0.2f, h, Door(2f));
            b.Wall(new Vector2(-hw, -hd), new Vector2(-hw, hd), 0.2f, h);
            b.Wall(new Vector2(hw, hd), new Vector2(hw, -hd), 0.2f, h, Window(3f));
            b.Wall(new Vector2(-hw + 0.1f, -2.5f), new Vector2(hw - 0.1f, -2.5f), 0.2f, h, Door(11f));        // storage room
            b.Roof(new Vector3(0, 0.2f + h + 0.1f, 0), new Vector3(w + 0.4f, 0.25f, d + 0.4f));
            b.Container("Counter", new Vector3(4.5f, 0.2f, 3.2f), new Vector3(2.8f, 1.0f, 0.8f), new Vector2Int(4, 3), "Store_Counter");
            b.Container("Shelf", new Vector3(-4f, 0.2f, 1.5f), new Vector3(4f, 1.6f, 0.7f), new Vector2Int(6, 4), "Store_Shelf", 0, true);
            b.Container("Shelf", new Vector3(-4f, 0.2f, -0.8f), new Vector3(4f, 1.6f, 0.7f), new Vector2Int(6, 4), "Store_Shelf", 0, true);
            b.Container("Shelf", new Vector3(1f, 0.2f, 0.4f), new Vector3(3f, 1.6f, 0.7f), new Vector2Int(5, 4), "Store_Shelf", 0, true);
            b.Container("Drinks Fridge", new Vector3(-6.4f, 0.2f, 3.5f), new Vector3(0.7f, 2f, 2.2f), new Vector2Int(4, 5), "Store_Shelf", 0, true);
            b.Container("Storage Shelf", new Vector3(-5f, 0.2f, -4.8f), new Vector3(3f, 2f, 0.7f), new Vector2Int(6, 4), "Garage_Shelf", 0, true);
            b.Container("Boxes", new Vector3(2f, 0.2f, -4.4f), new Vector3(1.5f, 1f, 1.2f), new Vector2Int(5, 3), "Store_Shelf");
            b.Container("Dumpster", new Vector3(0f, 0f, -7f), new Vector3(2f, 1.3f, 1.2f), new Vector2Int(6, 4), "Generic_Trash", 0, true);
            return Save(b.Root, BuildingDir + "/ConvenienceStore.prefab");
        }

        private static GameObject Garage()
        {
            const float w = 9f, d = 9f, h = 3.2f, hw = w / 2, hd = d / 2;
            var b = new Builder("Garage");
            b.Floor(new Vector3(0, 0.05f, 0), new Vector3(w, 0.3f, d));
            b.Wall(new Vector2(-hw, hd), new Vector2(hw, hd), 0.2f, h, Gap(4.5f, 3.8f, 2.6f));                   // big open garage door
            b.Wall(new Vector2(hw, -hd), new Vector2(-hw, -hd), 0.2f, h, Window(4.5f));
            b.Wall(new Vector2(-hw, -hd), new Vector2(-hw, hd), 0.2f, h, Door(2.5f));
            b.Wall(new Vector2(hw, hd), new Vector2(hw, -hd), 0.2f, h, Window(4.5f));
            b.Roof(new Vector3(0, 0.2f + h + 0.1f, 0), new Vector3(w + 0.4f, 0.2f, d + 0.4f));
            b.Container("Toolbox", new Vector3(3.8f, 0.2f, -3.6f), new Vector3(0.9f, 1.0f, 0.6f), new Vector2Int(4, 3), "Garage_Toolbox", 0, true);
            b.Container("Workbench", new Vector3(0.5f, 0.2f, -4f), new Vector3(2.6f, 0.95f, 0.8f), new Vector2Int(5, 3), "Garage_Toolbox");
            b.Container("Shelf", new Vector3(-4f, 0.2f, -2f), new Vector3(0.6f, 2f, 2.4f), new Vector2Int(5, 4), "Garage_Shelf", 0, true);
            b.Container("Shelf", new Vector3(4f, 0.2f, 0.5f), new Vector3(0.6f, 2f, 2.4f), new Vector2Int(5, 4), "Garage_Shelf", 0, true);
            b.Prop("Wrecked Car", new Vector3(-0.5f, 0.2f, 0.8f), new Vector3(1.9f, 1.3f, 4.2f));
            return Save(b.Root, BuildingDir + "/Garage.prefab");
        }
        #endregion
    }
}
