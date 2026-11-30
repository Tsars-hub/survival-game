using System.Collections.Generic;
using System.IO;
using DeadAlive.World;
using UnityEditor;
using UnityEngine;

namespace DeadAlive.EditorTools
{
    /// <summary>
    /// M2 A12: greybox tree species (LOD0/LOD1 + trunk-only capsule collider), undergrowth meshes, grass detail
    /// prefabs and per-biome forest parameters. Re-running keeps asset GUIDs (prefabs/meshes are overwritten in place).
    /// </summary>
    public static class ForestAssetsSetup
    {
        public const string TreeDir = WorldAssetsSetup.Root + "/Prefabs/World/Trees";
        public const string VegDir = WorldAssetsSetup.Root + "/Prefabs/World/Vegetation";
        public const string MeshDir = WorldAssetsSetup.Root + "/Art/Placeholders/Meshes";

        // Species order = terrain prototype index = BiomeDefinition.speciesWeights index.
        public static readonly string[] SpeciesIds = { "pine", "spruce", "fir", "birch", "oak", "beech", "maple", "dead_snag", "willow" };

        [MenuItem("Dead Alive/Setup/Generate Forest Assets")]
        public static void Generate()
        {
            foreach (var d in new[] { TreeDir, VegDir, MeshDir }) Directory.CreateDirectory(d);
            var settings = AssetDatabase.LoadAssetAtPath<WorldGenSettings>(WorldAssetsSetup.SettingsDir + "/WorldGenSettings.asset");
            if (settings == null) { Debug.LogError("[ForestAssetsSetup] Run Dead Alive/Setup/Generate World Assets first."); return; }

            settings.treeSpecies = BuildSpecies();
            settings.undergrowth = BuildUndergrowth();
            settings.grassPrefabs = new[]
            {
                MakeGrass("Grass_Green", Mat("M_GrassGreen", new Color(0.30f, 0.42f, 0.17f)), 0.55f),
                MakeGrass("Grass_Dry", Mat("M_GrassDry", new Color(0.55f, 0.50f, 0.28f)), 0.45f)
            };
            EditorUtility.SetDirty(settings);
            ConfigureBiomes(settings);
            AssetDatabase.SaveAssets();
            Debug.Log($"[ForestAssetsSetup] {settings.treeSpecies.Length} species, {settings.undergrowth.Length} undergrowth types, {settings.grassPrefabs.Length} grass prototypes.");
        }

        private static Material Mat(string name, Color c) => WorldAssetsSetup.GetOrCreateMaterial(name, WorldAssetsSetup.LitShader, c);

        #region Trees
        private enum Shape { Conifer, Spruce, Fir, Birch, Round, Tall, Wide, Snag, Willow }

        private static TreeSpecies[] BuildSpecies()
        {
            var bark = Mat("M_TreeTrunk", new Color(0.29f, 0.21f, 0.14f));
            var birchBark = Mat("M_TreeBirchBark", new Color(0.82f, 0.80f, 0.74f));
            var dead = Mat("M_TreeDead", new Color(0.35f, 0.31f, 0.25f));
            var pine = Mat("M_TreePine", new Color(0.11f, 0.22f, 0.12f));
            var spruce = Mat("M_TreeSpruce", new Color(0.08f, 0.18f, 0.12f));
            var fir = Mat("M_TreeFir", new Color(0.10f, 0.20f, 0.10f));
            var birch = Mat("M_TreeBirchLeaves", new Color(0.36f, 0.48f, 0.18f));
            var oak = Mat("M_TreeOakLeaves", new Color(0.20f, 0.31f, 0.12f));
            var beech = Mat("M_TreeBeechLeaves", new Color(0.24f, 0.36f, 0.13f));
            var maple = Mat("M_TreeMapleLeaves", new Color(0.27f, 0.35f, 0.11f));
            var willow = Mat("M_TreeWillowLeaves", new Color(0.30f, 0.40f, 0.20f));

            return new[]
            {
                Species("pine", MakeTree("Tree_Pine", Shape.Conifer, bark, pine), 2.5f, 1f),
                Species("spruce", MakeTree("Tree_Spruce", Shape.Spruce, bark, spruce), 2.5f, 1f),
                Species("fir", MakeTree("Tree_Fir", Shape.Fir, bark, fir), 2.5f, 1f),
                Species("birch", MakeTree("Tree_Birch", Shape.Birch, birchBark, birch), 2.2f, 0.9f),
                Species("oak", MakeTree("Tree_Oak", Shape.Round, bark, oak), 5f, 1.1f),
                Species("beech", MakeTree("Tree_Beech", Shape.Tall, bark, beech), 4f, 1.05f),
                Species("maple", MakeTree("Tree_Maple", Shape.Wide, bark, maple), 4f, 1f),
                Species("dead_snag", MakeTree("Tree_DeadSnag", Shape.Snag, dead, null), 2f, 0.9f),
                Species("willow", MakeTree("Tree_Willow", Shape.Willow, bark, willow), 4.5f, 0.95f)
            };
        }

        private static TreeSpecies Species(string id, GameObject prefab, float spacing, float scale) =>
            new TreeSpecies { id = id, prefab = prefab, minSpacing = spacing, scale = scale };

        private static GameObject MakeTree(string name, Shape shape, Material barkMat, Material leafMat)
        {
            var root = new GameObject(name);
            var t = root.transform;
            var lod0 = new List<Renderer>();
            var lod1 = new List<Renderer>();
            float trunkH, trunkR;
            switch (shape)
            {
                case Shape.Conifer:
                    trunkH = 9f; trunkR = 0.4f;
                    lod1.Add(R(PrimitiveType.Capsule, t, new Vector3(0, 8f, 0), new Vector3(3.4f, 5f, 3.4f), leafMat));
                    lod0.Add(R(PrimitiveType.Capsule, t, new Vector3(0, 11.5f, 0), new Vector3(2f, 3f, 2f), leafMat));
                    break;
                case Shape.Spruce:
                    trunkH = 10f; trunkR = 0.38f;
                    lod1.Add(R(PrimitiveType.Capsule, t, new Vector3(0, 6.5f, 0), new Vector3(4f, 5.5f, 4f), leafMat));
                    lod0.Add(R(PrimitiveType.Capsule, t, new Vector3(0, 10.5f, 0), new Vector3(2.6f, 3.5f, 2.6f), leafMat));
                    lod0.Add(R(PrimitiveType.Capsule, t, new Vector3(0, 13.5f, 0), new Vector3(1.3f, 2f, 1.3f), leafMat));
                    break;
                case Shape.Fir:
                    trunkH = 9f; trunkR = 0.36f;
                    lod1.Add(R(PrimitiveType.Capsule, t, new Vector3(0, 6f, 0), new Vector3(3.2f, 6f, 3.2f), leafMat));
                    lod0.Add(R(PrimitiveType.Capsule, t, new Vector3(0, 11f, 0), new Vector3(1.8f, 3f, 1.8f), leafMat));
                    break;
                case Shape.Birch:
                    trunkH = 8f; trunkR = 0.22f;
                    lod1.Add(R(PrimitiveType.Sphere, t, new Vector3(0, 8f, 0), new Vector3(3.2f, 5f, 3.2f), leafMat));
                    lod0.Add(R(PrimitiveType.Sphere, t, new Vector3(0.6f, 6.4f, 0.3f), new Vector3(2f, 2.6f, 2f), leafMat));
                    break;
                case Shape.Round:
                    trunkH = 5f; trunkR = 0.55f;
                    lod1.Add(R(PrimitiveType.Sphere, t, new Vector3(0, 7f, 0), new Vector3(7f, 5.5f, 7f), leafMat));
                    lod0.Add(R(PrimitiveType.Sphere, t, new Vector3(1.8f, 6.2f, 0.8f), new Vector3(4f, 3.5f, 4f), leafMat));
                    lod0.Add(R(PrimitiveType.Sphere, t, new Vector3(-1.6f, 6.6f, -1f), new Vector3(3.8f, 3.2f, 3.8f), leafMat));
                    break;
                case Shape.Tall:
                    trunkH = 8f; trunkR = 0.45f;
                    lod1.Add(R(PrimitiveType.Sphere, t, new Vector3(0, 10f, 0), new Vector3(5.5f, 7f, 5.5f), leafMat));
                    lod0.Add(R(PrimitiveType.Sphere, t, new Vector3(0.8f, 8f, 0.6f), new Vector3(3.2f, 3.4f, 3.2f), leafMat));
                    break;
                case Shape.Wide:
                    trunkH = 5.5f; trunkR = 0.42f;
                    lod1.Add(R(PrimitiveType.Sphere, t, new Vector3(0, 7.5f, 0), new Vector3(6f, 4.6f, 6f), leafMat));
                    lod0.Add(R(PrimitiveType.Sphere, t, new Vector3(-1.2f, 8.6f, 0.6f), new Vector3(3.5f, 2.8f, 3.5f), leafMat));
                    break;
                case Shape.Willow:
                    trunkH = 4f; trunkR = 0.5f;
                    lod1.Add(R(PrimitiveType.Sphere, t, new Vector3(0, 5.5f, 0), new Vector3(7f, 5f, 7f), leafMat));
                    lod0.Add(R(PrimitiveType.Capsule, t, new Vector3(2.4f, 3.6f, 0), new Vector3(1.6f, 2.4f, 1.6f), leafMat));
                    lod0.Add(R(PrimitiveType.Capsule, t, new Vector3(-2.2f, 3.6f, 0.8f), new Vector3(1.6f, 2.4f, 1.6f), leafMat));
                    break;
                default: // Snag
                    trunkH = 7f; trunkR = 0.35f;
                    var branch = R(PrimitiveType.Cylinder, t, new Vector3(0.7f, 5f, 0), new Vector3(0.14f, 1.2f, 0.14f), barkMat);
                    branch.transform.localRotation = Quaternion.Euler(0, 0, -50f);
                    lod0.Add(branch);
                    break;
            }
            var trunk = R(PrimitiveType.Cylinder, t, new Vector3(0, trunkH * 0.5f, 0), new Vector3(trunkR * 2f, trunkH * 0.5f, trunkR * 2f), barkMat);
            lod1.Insert(0, trunk);
            lod0.InsertRange(0, lod1);

            var col = root.AddComponent<CapsuleCollider>();
            col.radius = trunkR; col.height = Mathf.Min(trunkH, 6f); col.center = new Vector3(0, col.height * 0.5f, 0);
            var lod = root.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(0.06f, lod0.ToArray()), new LOD(0.004f, lod1.ToArray()) });
            lod.RecalculateBounds();

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{TreeDir}/{name}.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static Renderer R(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var r = WorldAssetsSetup.Prim(type, parent, pos, scale, mat);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return r;
        }
        #endregion

        #region Undergrowth & grass
        private struct Part { public PrimitiveType type; public Vector3 pos, scale, euler; }
        private static Part P(PrimitiveType t, Vector3 pos, Vector3 scale, Vector3 euler = default) => new Part { type = t, pos = pos, scale = scale, euler = euler };

        private static UndergrowthEntry[] BuildUndergrowth()
        {
            var bush = Mat("M_Bush", new Color(0.18f, 0.30f, 0.12f));
            var sapling = Mat("M_Sapling", new Color(0.22f, 0.36f, 0.14f));
            var fern = Mat("M_Fern", new Color(0.26f, 0.42f, 0.15f));
            var log = Mat("M_Log", new Color(0.30f, 0.23f, 0.16f));
            var rock = Mat("M_Boulder", new Color(0.45f, 0.44f, 0.42f));

            var bushMesh = MakeMesh("UG_Bush", P(PrimitiveType.Sphere, new Vector3(0, 0.55f, 0), new Vector3(1.6f, 1.1f, 1.5f)),
                P(PrimitiveType.Sphere, new Vector3(0.5f, 0.45f, 0.3f), new Vector3(1f, 0.8f, 1f)));
            var saplingMesh = MakeMesh("UG_Sapling", P(PrimitiveType.Cylinder, new Vector3(0, 0.8f, 0), new Vector3(0.08f, 0.8f, 0.08f)),
                P(PrimitiveType.Capsule, new Vector3(0, 1.9f, 0), new Vector3(0.9f, 0.8f, 0.9f)));
            var fernMesh = MakeMesh("UG_Fern",
                P(PrimitiveType.Cube, new Vector3(0.25f, 0.25f, 0), new Vector3(0.7f, 0.03f, 0.25f), new Vector3(0, 0, 35f)),
                P(PrimitiveType.Cube, new Vector3(-0.25f, 0.25f, 0), new Vector3(0.7f, 0.03f, 0.25f), new Vector3(0, 0, -35f)),
                P(PrimitiveType.Cube, new Vector3(0, 0.25f, 0.25f), new Vector3(0.25f, 0.03f, 0.7f), new Vector3(-35f, 0, 0)),
                P(PrimitiveType.Cube, new Vector3(0, 0.25f, -0.25f), new Vector3(0.25f, 0.03f, 0.7f), new Vector3(35f, 0, 0)));
            var logMesh = MakeMesh("UG_Log", P(PrimitiveType.Cylinder, new Vector3(0, 0.3f, 0), new Vector3(0.6f, 2f, 0.6f), new Vector3(0, 0, 90f)));
            var stumpMesh = MakeMesh("UG_Stump", P(PrimitiveType.Cylinder, new Vector3(0, 0.3f, 0), new Vector3(0.7f, 0.3f, 0.7f)));
            var boulderMesh = MakeMesh("UG_Boulder", P(PrimitiveType.Sphere, new Vector3(0, 0.35f, 0), new Vector3(1.6f, 1f, 1.4f)),
                P(PrimitiveType.Sphere, new Vector3(0.45f, 0.25f, 0.3f), new Vector3(0.9f, 0.7f, 0.9f)));

            return new[]
            {
                new UndergrowthEntry { id = "bush", mesh = bushMesh, material = bush, scaleRange = new Vector2(0.7f, 1.5f), weight = 3f, forestBias = 0.3f, drawDistance = 140f },
                new UndergrowthEntry { id = "sapling", mesh = saplingMesh, material = sapling, scaleRange = new Vector2(0.6f, 1.3f), weight = 2f, forestBias = 0.6f, drawDistance = 120f },
                new UndergrowthEntry { id = "fern", mesh = fernMesh, material = fern, scaleRange = new Vector2(0.7f, 1.4f), weight = 4f, forestBias = 0.85f, drawDistance = 70f },
                new UndergrowthEntry { id = "deadfall_log", mesh = logMesh, material = log, scaleRange = new Vector2(0.7f, 1.3f), weight = 0.8f, forestBias = 0.9f, collider = true,
                    colliderSize = new Vector3(4f, 0.6f, 0.6f), colliderCenter = new Vector3(0, 0.3f, 0), drawDistance = 160f, lying = true },
                new UndergrowthEntry { id = "stump", mesh = stumpMesh, material = log, scaleRange = new Vector2(0.7f, 1.3f), weight = 0.8f, forestBias = 0.7f, collider = true,
                    colliderSize = new Vector3(0.7f, 0.6f, 0.7f), colliderCenter = new Vector3(0, 0.3f, 0), drawDistance = 110f },
                new UndergrowthEntry { id = "boulder", mesh = boulderMesh, material = rock, scaleRange = new Vector2(0.6f, 2.2f), weight = 1f, forestBias = 0f, collider = true,
                    colliderSize = new Vector3(1.6f, 0.9f, 1.4f), colliderCenter = new Vector3(0, 0.35f, 0), drawDistance = 240f },
            };
        }

        private static GameObject MakeGrass(string name, Material mat, float height)
        {
            var mesh = MakeMesh("Mesh_" + name,
                P(PrimitiveType.Cube, new Vector3(0, height * 0.5f, 0), new Vector3(0.5f, height, 0.02f)),
                P(PrimitiveType.Cube, new Vector3(0, height * 0.5f, 0), new Vector3(0.5f, height, 0.02f), new Vector3(0, 60f, 0)),
                P(PrimitiveType.Cube, new Vector3(0, height * 0.5f, 0), new Vector3(0.5f, height, 0.02f), new Vector3(0, -60f, 0)));
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{VegDir}/{name}.prefab");
            Object.DestroyImmediate(go);
            return prefab;
        }

        /// <summary>Combines built-in primitive meshes into one mesh asset (overwritten in place to keep its GUID).</summary>
        private static Mesh MakeMesh(string name, params Part[] parts)
        {
            var combine = new CombineInstance[parts.Length];
            var temps = new List<GameObject>();
            for (int i = 0; i < parts.Length; i++)
            {
                var g = GameObject.CreatePrimitive(parts[i].type);
                temps.Add(g);
                combine[i] = new CombineInstance
                {
                    mesh = g.GetComponent<MeshFilter>().sharedMesh,
                    transform = Matrix4x4.TRS(parts[i].pos, Quaternion.Euler(parts[i].euler), parts[i].scale)
                };
            }
            var m = new Mesh { name = name };
            m.CombineMeshes(combine, true, true);
            m.RecalculateBounds();
            foreach (var g in temps) Object.DestroyImmediate(g);

            string path = $"{MeshDir}/{name}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null) { AssetDatabase.CreateAsset(m, path); return m; }
            existing.Clear();
            existing.SetVertices(m.vertices); existing.SetNormals(m.normals); existing.SetUVs(0, m.uv);
            existing.SetTriangles(m.triangles, 0);
            existing.RecalculateBounds();
            Object.DestroyImmediate(m);
            EditorUtility.SetDirty(existing);
            return existing;
        }
        #endregion

        #region Biomes
        private static void ConfigureBiomes(WorldGenSettings s)
        {
            //                                       pine spruce fir  birch oak  beech maple dead willow
            Set(s, BiomeType.Ocean, 0, 0, null, 0, 0f);
            Set(s, BiomeType.Lake, 0, 0, null, 0, 0f);
            Set(s, BiomeType.Beach, 0, 8, new[] { 1f, 0, 0, 0.3f, 0, 0, 0, 0.3f, 0 }, 25, 0.25f);
            Set(s, BiomeType.Plains, 0, 30, new[] { 0.5f, 0, 0, 1.5f, 2f, 0.5f, 1f, 0.2f, 0.2f }, 40, 1f);
            Set(s, BiomeType.Forest, 150, 400, new[] { 3f, 2.5f, 1.5f, 1.2f, 1f, 1.2f, 0.8f, 0.3f, 0 }, 260, 0.35f);
            Set(s, BiomeType.Hills, 20, 140, new[] { 2f, 1f, 0.5f, 1f, 1f, 0.3f, 0.3f, 0.3f, 0 }, 90, 0.7f);
            Set(s, BiomeType.Mountains, 10, 180, new[] { 1.5f, 3f, 2.5f, 0.2f, 0, 0, 0, 0.5f, 0 }, 60, 0.3f);
            Set(s, BiomeType.Swamp, 40, 120, new[] { 0, 0, 0, 1f, 0, 0, 0, 1.5f, 3f }, 150, 0.8f);
        }

        private static void Set(WorldGenSettings s, BiomeType t, float min, float max, float[] weights, float undergrowth, float grass)
        {
            var b = s.GetBiome(t);
            if (b == null) { Debug.LogWarning($"[ForestAssetsSetup] Missing biome {t}."); return; }
            b.densityRange = new Vector2(min, max);
            b.speciesWeights = weights ?? new float[SpeciesIds.Length];
            b.undergrowthDensity = undergrowth;
            b.grassDensity = grass;
            b.treeLine = 520f;
            EditorUtility.SetDirty(b);
        }
        #endregion
    }
}
