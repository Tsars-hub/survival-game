using System.IO;
using DeadAlive.World;
using UnityEditor;
using UnityEngine;

namespace DeadAlive.EditorTools
{
    /// <summary>Generates placeholder world assets (terrain layers, materials, trees, biomes, settings).</summary>
    public static class WorldAssetsSetup
    {
        public const string Root = "Assets/_DeadAlive";
        public const string MatDir = Root + "/Art/Placeholders/Materials";
        public const string TexDir = Root + "/Art/Placeholders/Textures";
        public const string LayerDir = Root + "/Art/Placeholders/TerrainLayers";
        public const string BiomeDir = Root + "/Data/Biomes";
        public const string SettingsDir = Root + "/Data/Settings";
        public const string TreeDir = Root + "/Prefabs/World";

        [MenuItem("Dead Alive/Setup/Generate World Assets")]
        public static void Generate()
        {
            foreach (var d in new[] { MatDir, TexDir, LayerDir, BiomeDir, SettingsDir, TreeDir }) Directory.CreateDirectory(d);

            var layers = new TerrainLayer[TerrainLayerIndex.Count];
            layers[TerrainLayerIndex.Grass] = MakeLayer("Grass", new Color(0.27f, 0.36f, 0.17f), 0.18f, 6f);
            layers[TerrainLayerIndex.DryGrass] = MakeLayer("DryGrass", new Color(0.50f, 0.46f, 0.27f), 0.15f, 6f);
            layers[TerrainLayerIndex.ForestFloor] = MakeLayer("ForestFloor", new Color(0.24f, 0.19f, 0.12f), 0.2f, 5f);
            layers[TerrainLayerIndex.Rock] = MakeLayer("Rock", new Color(0.42f, 0.41f, 0.39f), 0.25f, 8f);
            layers[TerrainLayerIndex.Sand] = MakeLayer("Sand", new Color(0.74f, 0.68f, 0.50f), 0.08f, 5f);
            layers[TerrainLayerIndex.Mud] = MakeLayer("Mud", new Color(0.25f, 0.22f, 0.16f), 0.15f, 5f);
            layers[TerrainLayerIndex.Snow] = MakeLayer("Snow", new Color(0.90f, 0.91f, 0.94f), 0.05f, 6f);
            layers[TerrainLayerIndex.Asphalt] = MakeLayer("Asphalt", new Color(0.17f, 0.17f, 0.18f), 0.1f, 4f);

            var terrainMat = GetOrCreateMaterial("M_Terrain", Shader.Find("Universal Render Pipeline/Terrain/Lit"), Color.white);
            var waterMat = GetOrCreateMaterial("M_Water", Shader.Find("Universal Render Pipeline/Lit"), new Color(0.08f, 0.17f, 0.2f));
            waterMat.SetFloat("_Smoothness", 0.92f);

            var trunk = GetOrCreateMaterial("M_TreeTrunk", LitShader, new Color(0.29f, 0.21f, 0.14f));
            var leaves = GetOrCreateMaterial("M_TreeLeaves", LitShader, new Color(0.20f, 0.33f, 0.14f));
            var pine = GetOrCreateMaterial("M_TreePine", LitShader, new Color(0.11f, 0.22f, 0.12f));
            var dead = GetOrCreateMaterial("M_TreeDead", LitShader, new Color(0.35f, 0.31f, 0.25f));

            var trees = new[]
            {
                MakeTree("Tree_Pine", trunk, pine, true),
                MakeTree("Tree_Deciduous", trunk, leaves, false),
                MakeTree("Tree_Dead", dead, null, false)
            };

            var biomes = new[]
            {
                MakeBiome(BiomeType.Ocean, "Ocean", 0f, new int[0], 14f, 0f),
                MakeBiome(BiomeType.Lake, "Lake", 0f, new int[0], 14f, 0f),
                MakeBiome(BiomeType.Beach, "Beach", 0.01f, new[] { 2 }, 18f, 0.1f),
                MakeBiome(BiomeType.Plains, "Plains", 0.03f, new[] { 1, 2 }, 17f, 0.25f),
                MakeBiome(BiomeType.Forest, "Forest", 0.5f, new[] { 0, 0, 1, 1, 2 }, 14f, 0.2f),
                MakeBiome(BiomeType.Hills, "Hills", 0.12f, new[] { 0, 1 }, 13f, 0.12f),
                MakeBiome(BiomeType.Mountains, "Mountains", 0.08f, new[] { 0, 2 }, 9f, 0.05f),
                MakeBiome(BiomeType.Swamp, "Swamp", 0.22f, new[] { 2, 1 }, 16f, 0.2f),
            };

            string settingsPath = SettingsDir + "/WorldGenSettings.asset";
            var settings = AssetDatabase.LoadAssetAtPath<WorldGenSettings>(settingsPath);
            if (settings == null) { settings = ScriptableObject.CreateInstance<WorldGenSettings>(); AssetDatabase.CreateAsset(settings, settingsPath); }
            settings.terrainLayers = layers;
            settings.terrainMaterial = terrainMat;
            settings.waterMaterial = waterMat;
            settings.treePrefabs = trees;
            settings.biomes = biomes;
            EditorUtility.SetDirty(settings);
            GenerateM2Assets();
            AssetDatabase.SaveAssets();
            Debug.Log("[WorldAssetsSetup] World assets generated.");
        }

        public const string WorldDataDir = Root + "/Data/World";
        public static string HydrologyPath => WorldDataDir + "/HydrologySettings.asset";
        public static string RoadSettingsPath => WorldDataDir + "/RoadSettings.asset";
        public static string DensityPath => WorldDataDir + "/SettlementDensityProfile.asset";
        public static string NamePartsPath => WorldDataDir + "/NameParts.asset";

        /// <summary>M2 layout inputs. Existing assets keep their tuned values; only references are refreshed.</summary>
        [MenuItem("Dead Alive/Setup/Generate M2 World Gen Assets")]
        public static void GenerateM2Assets()
        {
            Directory.CreateDirectory(WorldDataDir);
            Directory.CreateDirectory(MatDir);
            GetOrCreate<HydrologySettings>(HydrologyPath);
            GetOrCreate<SettlementDensityProfile>(DensityPath);
            GetOrCreate<NameParts>(NamePartsPath);
            var roads = GetOrCreate<RoadSettings>(RoadSettingsPath);
            roads.asphaltMaterial = GetOrCreateMaterial("M_RoadAsphalt", LitShader, new Color(0.16f, 0.16f, 0.17f));
            roads.asphaltMaterial.SetFloat("_Smoothness", 0.15f);
            roads.bridgeMaterial = GetOrCreateMaterial("M_BridgeConcrete", LitShader, new Color(0.48f, 0.47f, 0.45f));
            EditorUtility.SetDirty(roads);
            AssetDatabase.SaveAssets();
        }

        public static T GetOrCreate<T>(string path) where T : ScriptableObject
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a != null) return a;
            a = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(a, path);
            return a;
        }

        public static Shader LitShader => Shader.Find("Universal Render Pipeline/Lit");

        public static Material GetOrCreateMaterial(string name, Shader shader, Color color)
        {
            string path = $"{MatDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
            m.shader = shader;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            m.color = color;
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        private static TerrainLayer MakeLayer(string name, Color c, float variation, float tile)
        {
            string texPath = $"{TexDir}/T_{name}.png";
            var tex = new Texture2D(256, 256, TextureFormat.RGB24, true);
            var rnd = new System.Random(name.GetHashCode());
            float ox = rnd.Next(0, 1000), oy = rnd.Next(0, 1000);
            for (int y = 0; y < 256; y++)
                for (int x = 0; x < 256; x++)
                {
                    // Tileable-ish noise via periodic sampling.
                    float n = Mathf.PerlinNoise(ox + Mathf.Sin(x / 256f * Mathf.PI * 2f) * 3f, oy + Mathf.Sin(y / 256f * Mathf.PI * 2f) * 3f) * 0.6f
                              + (float)rnd.NextDouble() * 0.4f;
                    float k = 1f + (n - 0.5f) * variation * 2f;
                    tex.SetPixel(x, y, new Color(c.r * k, c.g * k, c.b * k));
                }
            tex.Apply();
            File.WriteAllBytes(texPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(texPath);
            var imported = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

            string layerPath = $"{LayerDir}/TL_{name}.terrainlayer";
            var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(layerPath);
            if (layer == null) { layer = new TerrainLayer(); AssetDatabase.CreateAsset(layer, layerPath); }
            layer.diffuseTexture = imported;
            layer.tileSize = new Vector2(tile, tile);
            layer.smoothness = name == "Snow" ? 0.4f : 0.05f;
            EditorUtility.SetDirty(layer);
            return layer;
        }

        private static GameObject MakeTree(string name, Material trunkMat, Material foliageMat, bool conifer)
        {
            string path = $"{TreeDir}/{name}.prefab";
            var root = new GameObject(name);
            var trunk = Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, conifer ? 3f : 2.5f, 0), new Vector3(0.45f, conifer ? 3f : 2.5f, 0.45f), trunkMat);
            var renderers = new System.Collections.Generic.List<Renderer> { trunk };
            if (foliageMat != null)
            {
                if (conifer)
                {
                    renderers.Add(Prim(PrimitiveType.Capsule, root.transform, new Vector3(0, 6.5f, 0), new Vector3(3.2f, 4.5f, 3.2f), foliageMat));
                    renderers.Add(Prim(PrimitiveType.Capsule, root.transform, new Vector3(0, 9.5f, 0), new Vector3(2f, 3f, 2f), foliageMat));
                }
                else
                {
                    renderers.Add(Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, 6.2f, 0), new Vector3(5f, 4.2f, 5f), foliageMat));
                }
            }
            var col = root.AddComponent<CapsuleCollider>();
            col.radius = 0.35f; col.height = 6f; col.center = new Vector3(0, 3f, 0);
            var lod = root.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(0.015f, renderers.ToArray()) });
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        public static Renderer Prim(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var g = GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = scale;
            var r = g.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            return r;
        }

        private static BiomeDefinition MakeBiome(BiomeType t, string name, float density, int[] trees, float temp, float wildZ)
        {
            string path = $"{BiomeDir}/Biome_{name}.asset";
            var b = AssetDatabase.LoadAssetAtPath<BiomeDefinition>(path);
            if (b == null) { b = ScriptableObject.CreateInstance<BiomeDefinition>(); AssetDatabase.CreateAsset(b, path); }
            b.type = t; b.displayName = name; b.treeDensity = density; b.treePrototypeIndices = trees;
            b.baseTemperatureC = temp; b.wildZombieDensity = wildZ;
            EditorUtility.SetDirty(b);
            return b;
        }
    }
}
