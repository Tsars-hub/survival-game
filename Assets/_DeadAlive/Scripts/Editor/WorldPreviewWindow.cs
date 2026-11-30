using DeadAlive.World;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace DeadAlive.EditorTools
{
    /// <summary>Renders a biome/height map for a seed without entering Play Mode.</summary>
    public class WorldPreviewWindow : EditorWindow
    {
        private WorldGenSettings _settings;
        private int _seed = 1337;
        private int _worldSize = 8192;
        private int _resolution = 512;
        private Texture2D _tex;

        [MenuItem("Dead Alive/World Preview")]
        public static void Open() => GetWindow<WorldPreviewWindow>("World Preview");

        private void OnEnable()
        {
            if (_settings == null)
                _settings = AssetDatabase.LoadAssetAtPath<WorldGenSettings>("Assets/_DeadAlive/Data/Settings/WorldGenSettings.asset");
        }

        private void OnGUI()
        {
            _settings = (WorldGenSettings)EditorGUILayout.ObjectField("Settings", _settings, typeof(WorldGenSettings), false);
            _seed = EditorGUILayout.IntField("Seed", _seed);
            _worldSize = EditorGUILayout.IntField("World Size (m)", _worldSize);
            _resolution = EditorGUILayout.IntSlider("Resolution", _resolution, 128, 1024);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Generate") && _settings != null) _tex = Render(_settings, _seed, _worldSize, _resolution);
                if (GUILayout.Button("Random Seed")) { _seed = Random.Range(int.MinValue, int.MaxValue); if (_settings != null) _tex = Render(_settings, _seed, _worldSize, _resolution); }
            }
            if (_tex != null)
            {
                float size = Mathf.Min(position.width - 10, position.height - 110);
                var r = GUILayoutUtility.GetRect(size, size, GUILayout.ExpandWidth(false));
                EditorGUI.DrawPreviewTexture(r, _tex);
            }
        }

        public static Color BiomeColor(BiomeType b) => b switch
        {
            BiomeType.Ocean => new Color(0.1f, 0.2f, 0.4f),
            BiomeType.Lake => new Color(0.15f, 0.35f, 0.55f),
            BiomeType.Beach => new Color(0.85f, 0.8f, 0.55f),
            BiomeType.Plains => new Color(0.6f, 0.7f, 0.35f),
            BiomeType.Forest => new Color(0.15f, 0.4f, 0.15f),
            BiomeType.Hills => new Color(0.45f, 0.55f, 0.3f),
            BiomeType.Mountains => new Color(0.5f, 0.48f, 0.45f),
            BiomeType.Swamp => new Color(0.3f, 0.35f, 0.2f),
            _ => Color.magenta
        };

        public static Texture2D Render(WorldGenSettings s, int seed, int worldSize, int res)
        {
            var g = s.BuildParams(seed, worldSize);
            var zones = new NativeArray<FlattenZone>(0, Allocator.Temp);
            var tex = new Texture2D(res, res, TextureFormat.RGB24, false) { filterMode = FilterMode.Point };
            float half = worldSize * 0.5f;
            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    float wx = -half + (x + 0.5f) / res * worldSize, wz = -half + (y + 0.5f) / res * worldSize;
                    float h = WorldNoise.Height(g, zones, wx, wz);
                    var c = BiomeColor(WorldNoise.Classify(g, wx, wz, h));
                    float shade = 0.7f + 0.3f * Mathf.Clamp01(h / s.maxHeight * 2f);
                    tex.SetPixel(x, y, c * shade);
                }
            zones.Dispose();
            tex.Apply();
            return tex;
        }
    }
}
