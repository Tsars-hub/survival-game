using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.AI;
using DeadAlive.Gameplay.Interaction;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Items;
using DeadAlive.Gameplay.Player;
using DeadAlive.Networking;
using DeadAlive.UI;
using DeadAlive.World;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DeadAlive.EditorTools
{
    /// <summary>Creates the Bootstrap, MainMenu and World scenes and registers them in the build scene list.</summary>
    public static class SceneSetup
    {
        public const string SceneDir = WorldAssetsSetup.Root + "/Scenes";
        public const string BootstrapScene = SceneDir + "/Bootstrap.unity";
        public const string MainMenuScene = SceneDir + "/MainMenu.unity";
        public const string WorldScene = SceneDir + "/World.unity";
        private const string PanelSettingsPath = WorldAssetsSetup.Root + "/UI/PanelSettings.asset";

        [MenuItem("Dead Alive/Setup/Generate Scenes")]
        public static void Generate()
        {
            var panel = CreatePanelSettings();
            CreateBootstrap();
            CreateMainMenu(panel);
            CreateWorld(panel);
            var scenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(BootstrapScene, true),
                new EditorBuildSettingsScene(MainMenuScene, true),
                new EditorBuildSettingsScene(WorldScene, true)
            };
            foreach (var s in EditorBuildSettings.scenes)
                if (s.path != BootstrapScene && s.path != MainMenuScene && s.path != WorldScene) scenes.Add(new EditorBuildSettingsScene(s.path, false));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[SceneSetup] Scenes generated.");
        }

        private static PanelSettings CreatePanelSettings()
        {
            var p = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (p == null) { p = ScriptableObject.CreateInstance<PanelSettings>(); AssetDatabase.CreateAsset(p, PanelSettingsPath); }
            p.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            p.referenceResolution = new Vector2Int(1920, 1080);
            p.match = 0.5f;
            EditorUtility.SetDirty(p);
            return p;
        }

        /// <summary>
        /// Writes UIDocument references through SerializedObject. Setting the C# properties in edit mode does not
        /// reliably reach the serialized fields, which left scenes with no PanelSettings (blank UI in builds).
        /// </summary>
        public static void AssignDocument(UIDocument doc, PanelSettings panel, VisualTreeAsset tree)
        {
            var so = new SerializedObject(doc);
            so.FindProperty("m_PanelSettings").objectReferenceValue = panel;
            so.FindProperty("sourceAsset").objectReferenceValue = tree;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(doc);
        }

        private static void AddEventSystem()
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<UnityEngine.EventSystems.EventSystem>();
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        }

        private static Camera AddCamera(string name, Color bg, bool skybox)
        {
            var go = new GameObject(name) { tag = "MainCamera" };
            var cam = go.AddComponent<Camera>();
            cam.clearFlags = skybox ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            cam.backgroundColor = bg;
            go.AddComponent<AudioListener>();
            go.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            return cam;
        }

        private static void CreateBootstrap()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AddCamera("Bootstrap Camera", Color.black, false);
            var go = new GameObject("NetworkManager");
            var nm = go.AddComponent<NetworkManager>();
            var transport = go.AddComponent<UnityTransport>();
            nm.NetworkConfig ??= new NetworkConfig();
            nm.NetworkConfig.NetworkTransport = transport;
            nm.NetworkConfig.ConnectionApproval = true;
            nm.NetworkConfig.EnableSceneManagement = true;
            nm.NetworkConfig.TickRate = 30;
            nm.NetworkConfig.PlayerPrefab = null;
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabSetup.NetworkPrefabsPath);
            nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Clear();
            nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(list);
            var boot = go.AddComponent<NetworkBootstrap>();
            PrefabSetup.Set(boot, "_defaultSettings", AssetDatabase.LoadAssetAtPath<ServerSettings>(WorldAssetsSetup.Root + "/Data/Settings/ServerSettings.asset"));
            EditorSceneManager.SaveScene(scene, BootstrapScene);
        }

        private static void CreateMainMenu(PanelSettings panel)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AddCamera("Menu Camera", new Color(0.05f, 0.06f, 0.05f), false);
            var ui = new GameObject("MainMenuUI");
            var doc = ui.AddComponent<UIDocument>();
            AssignDocument(doc, panel, AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(WorldAssetsSetup.Root + "/UI/UXML/MainMenu.uxml"));
            ui.AddComponent<MainMenuController>();
            AddEventSystem();
            EditorSceneManager.SaveScene(scene, MainMenuScene);
        }

        private static void CreateWorld(PanelSettings panel)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");

            // Camera with Cinemachine brain
            var cam = AddCamera("Main Camera", Color.black, true);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 2200f;
            cam.transform.position = new Vector3(0, 300, 0);
            var brain = cam.gameObject.AddComponent<Unity.Cinemachine.CinemachineBrain>();
            brain.DefaultBlend = new Unity.Cinemachine.CinemachineBlendDefinition(Unity.Cinemachine.CinemachineBlendDefinition.Styles.EaseInOut, 0.35f);

            // Lights
            var sunGo = new GameObject("Sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional; sun.shadows = LightShadows.Soft; sun.intensity = 1.2f;
            sunGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalLightData>();
            var moonGo = new GameObject("Moon");
            var moon = moonGo.AddComponent<Light>();
            moon.type = LightType.Directional; moon.shadows = LightShadows.None; moon.intensity = 0.06f; moon.color = new Color(0.6f, 0.7f, 1f);
            moonGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalLightData>();
            RenderSettings.sun = sun;

            // Post-processing volume (reuse the project's sample profile)
            var volGo = new GameObject("Global Volume");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/SampleSceneProfile.asset");

            // World (in-scene NetworkObject)
            var worldGo = new GameObject("World");
            var gen = worldGo.AddComponent<WorldGenerator>();
            var stamper = worldGo.AddComponent<SettlementStamper>();
            var streamer = worldGo.AddComponent<WorldStreamer>();
            var lighting = worldGo.AddComponent<WorldLighting>();
            var systemsSpawner = worldGo.AddComponent<WorldSystemsSpawner>();
            var water = worldGo.AddComponent<WaterMeshBuilder>();
            PrefabSetup.Set(gen, "_settings", AssetDatabase.LoadAssetAtPath<WorldGenSettings>(WorldAssetsSetup.SettingsDir + "/WorldGenSettings.asset"));
            PrefabSetup.Set(gen, "_catalog", AssetDatabase.LoadAssetAtPath<BuildingCatalog>(PrefabSetup.CatalogPath));
            PrefabSetup.Set(gen, "_hydrology", AssetDatabase.LoadAssetAtPath<HydrologySettings>(WorldAssetsSetup.HydrologyPath));
            PrefabSetup.Set(gen, "_roads", AssetDatabase.LoadAssetAtPath<RoadSettings>(WorldAssetsSetup.RoadSettingsPath));
            PrefabSetup.Set(gen, "_density", AssetDatabase.LoadAssetAtPath<SettlementDensityProfile>(WorldAssetsSetup.DensityPath));
            PrefabSetup.Set(gen, "_names", AssetDatabase.LoadAssetAtPath<NameParts>(WorldAssetsSetup.NamePartsPath));
            PrefabSetup.Set(gen, "_buildings", AssetDatabase.LoadAssetAtPath<BuildingLibrary>(BuildingAssetsSetup.LibraryPath));
            PrefabSetup.Set(water, "_generator", gen);
            PrefabSetup.Set(water, "_streamer", streamer);
            var roadMeshes = worldGo.AddComponent<RoadMeshBuilder>();
            PrefabSetup.Set(roadMeshes, "_generator", gen);
            PrefabSetup.Set(roadMeshes, "_streamer", streamer);
            var vegetation = worldGo.AddComponent<VegetationScatterProvider>();
            PrefabSetup.Set(vegetation, "_generator", gen);
            PrefabSetup.Set(vegetation, "_streamer", streamer);
            PrefabSetup.Set(stamper, "_generator", gen);
            PrefabSetup.Set(stamper, "_navMeshLayers", (LayerMask)LayerMask.GetMask("Default", "Terrain", "Building"));
            PrefabSetup.Set(streamer, "_generator", gen);
            PrefabSetup.Set(streamer, "_stamper", stamper);
            PrefabSetup.Set(lighting, "_sun", sun);
            PrefabSetup.Set(lighting, "_moon", moon);
            PrefabSetup.Set(systemsSpawner, "_systemsPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(PrefabSetup.WorldSystemsPath).GetComponent<NetworkObject>());

            // Server-side game systems (plain MonoBehaviours, inert on clients)
            var sys = new GameObject("GameSystems");
            var containers = sys.AddComponent<ContainerService>();
            var worldItems = sys.AddComponent<WorldItemService>();
            var death = sys.AddComponent<PlayerDeathHandler>();
            var director = sys.AddComponent<ZombieDirector>();
            sys.AddComponent<SaveManager>();
            var spawner = sys.AddComponent<PlayerSpawnManager>();
            PrefabSetup.Set(containers, "_database", AssetDatabase.LoadAssetAtPath<ItemDatabase>(WorldAssetsSetup.Root + "/Data/Items/ItemDatabase.asset"));
            PrefabSetup.Set(worldItems, "_worldItemPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(PrefabSetup.WorldItemPath).GetComponent<WorldItem>());
            PrefabSetup.Set(death, "_corpsePrefab", AssetDatabase.LoadAssetAtPath<GameObject>(PrefabSetup.CorpsePath).GetComponent<PlayerCorpse>());
            PrefabSetup.Set(director, "_stamper", stamper);
            PrefabSetup.Set(director, "_zombiePrefab", AssetDatabase.LoadAssetAtPath<GameObject>(PrefabSetup.ZombiePath).GetComponent<Zombie>());
            PrefabSetup.Set(spawner, "_playerPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(PrefabSetup.PlayerPath).GetComponent<NetworkObject>());
            PrefabSetup.Set(spawner, "_generator", gen);

            // UI
            var ui = new GameObject("GameUI");
            var doc = ui.AddComponent<UIDocument>();
            AssignDocument(doc, panel, AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(WorldAssetsSetup.Root + "/UI/UXML/GameUI.uxml"));
            ui.AddComponent<GameUIController>();
            AddEventSystem();

            EditorSceneManager.SaveScene(scene, WorldScene);
        }
    }
}
