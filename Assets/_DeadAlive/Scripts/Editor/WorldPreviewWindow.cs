using System.Collections.Generic;
using System.IO;
using DeadAlive.World;
using UnityEditor;
using UnityEngine;

namespace DeadAlive.EditorTools
{
    /// <summary>
    /// Generates a full world layout (hydrology, sites, roads, lots) for a seed without entering Play Mode and renders
    /// it with <see cref="WorldMapRenderer"/>: overlays, per-stage timings, counts, warnings, settlement zoom and PNG export.
    /// </summary>
    public class WorldPreviewWindow : EditorWindow
    {
        private LayoutInputs _in = new LayoutInputs();
        private BuildingLibrary _library;
        private bool _showInputs;
        private int _seed = 1234;
        private int _worldSize = 8192;
        private int _resolution = 1024;
        private bool _water = true, _roads = true, _lots = true, _bounds = true, _forest = true;

        private WorldLayout _layout;
        private WorldLayoutBuilder _builder;
        private Texture2D _tex;
        private int _focus = -1;           // settlement index for zoom (-1 = whole world)
        private float _zoomMargin = 80f;
        private Vector2 _regionMin; private float _regionSize;
        private Vector2 _scroll;
        private string _stats = "";
        private double _genMs, _renderMs;
        private int _bytes;

        [MenuItem("Dead Alive/World Preview")]
        public static void Open() => GetWindow<WorldPreviewWindow>("World Preview");

        private void OnEnable()
        {
            wantsMouseMove = true;
            _in.world ??=AssetDatabase.LoadAssetAtPath<WorldGenSettings>(WorldAssetsSetup.SettingsDir + "/WorldGenSettings.asset");
            _in.hydrology ??= AssetDatabase.LoadAssetAtPath<HydrologySettings>(WorldAssetsSetup.HydrologyPath);
            _in.roads ??= AssetDatabase.LoadAssetAtPath<RoadSettings>(WorldAssetsSetup.RoadSettingsPath);
            _in.density ??= AssetDatabase.LoadAssetAtPath<SettlementDensityProfile>(WorldAssetsSetup.DensityPath);
            _in.names ??= AssetDatabase.LoadAssetAtPath<NameParts>(WorldAssetsSetup.NamePartsPath);
            _in.catalog ??= AssetDatabase.LoadAssetAtPath<BuildingCatalog>(PrefabSetup.CatalogPath);
            _library ??= AssetDatabase.LoadAssetAtPath<BuildingLibrary>(BuildingAssetsSetup.LibraryPath);
        }

        private void OnDisable() { if (_tex != null) DestroyImmediate(_tex); }

        private void OnGUI()
        {
            _showInputs = EditorGUILayout.Foldout(_showInputs, "Layout inputs", true);
            if (_showInputs)
            {
                EditorGUI.indentLevel++;
                _in.world = (WorldGenSettings)EditorGUILayout.ObjectField("World Gen", _in.world, typeof(WorldGenSettings), false);
                _in.hydrology = (HydrologySettings)EditorGUILayout.ObjectField("Hydrology", _in.hydrology, typeof(HydrologySettings), false);
                _in.roads = (RoadSettings)EditorGUILayout.ObjectField("Roads", _in.roads, typeof(RoadSettings), false);
                _in.density = (SettlementDensityProfile)EditorGUILayout.ObjectField("Density", _in.density, typeof(SettlementDensityProfile), false);
                _in.names = (NameParts)EditorGUILayout.ObjectField("Names", _in.names, typeof(NameParts), false);
                _in.catalog = (BuildingCatalog)EditorGUILayout.ObjectField("Prefab Catalog", _in.catalog, typeof(BuildingCatalog), false);
                _library = (BuildingLibrary)EditorGUILayout.ObjectField("Building Library", _library, typeof(BuildingLibrary), false);
                EditorGUI.indentLevel--;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _seed = EditorGUILayout.IntField("Seed", _seed);
                _worldSize = EditorGUILayout.IntField("Size (m)", _worldSize, GUILayout.MaxWidth(220));
            }
            _resolution = EditorGUILayout.IntSlider("Resolution", _resolution, 256, 2048);
            using (new EditorGUILayout.HorizontalScope())
            {
                bool w = GUILayout.Toggle(_water, "Water", "Button"), r = GUILayout.Toggle(_roads, "Roads", "Button");
                bool l = GUILayout.Toggle(_lots, "Lots/Fields", "Button"), b = GUILayout.Toggle(_bounds, "Settlements", "Button");
                bool f = GUILayout.Toggle(_forest, "Forest density", "Button");
                if ((w != _water || r != _roads || l != _lots || b != _bounds || f != _forest) && _layout != null) { _water = w; _roads = r; _lots = l; _bounds = b; _forest = f; Render(); }
                _water = w; _roads = r; _lots = l; _bounds = b; _forest = f;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUI.enabled = _in.IsValid;
                if (GUILayout.Button("Generate Layout", GUILayout.Height(24))) Generate();
                if (GUILayout.Button("Random Seed", GUILayout.Height(24))) { _seed = Random.Range(1, int.MaxValue); Generate(); }
                GUI.enabled = _tex != null;
                if (GUILayout.Button("Export PNG", GUILayout.Height(24))) Export();
                GUI.enabled = true;
            }
            if (!_in.IsValid) EditorGUILayout.HelpBox("Missing inputs – run Dead Alive/Setup/Generate M2 World Gen Assets.", MessageType.Warning);

            if (_layout != null)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var names = new List<string> { "Whole world" };
                    foreach (var s in _layout.settlements) names.Add($"{s.name} ({s.type}, {s.lots.Count} lots)");
                    int sel = EditorGUILayout.Popup("Zoom", _focus + 1, names.ToArray()) - 1;
                    _zoomMargin = EditorGUILayout.Slider(_zoomMargin, 0f, 600f, GUILayout.MaxWidth(200));
                    if (sel != _focus || GUILayout.Button("Refresh", GUILayout.MaxWidth(70))) { _focus = sel; Render(); }
                }
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            if (_tex != null)
            {
                float size = Mathf.Min(position.width - 20, position.height - 80);
                var rect = GUILayoutUtility.GetRect(size, size, GUILayout.ExpandWidth(false));
                EditorGUI.DrawPreviewTexture(rect, _tex);
                DrawHover(rect);
            }
            if (!string.IsNullOrEmpty(_stats)) EditorGUILayout.HelpBox(_stats, MessageType.None);
            if (_builder != null && _builder.Warnings.Count > 0)
                foreach (var w in _builder.Warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            EditorGUILayout.EndScrollView();
        }

        private void Generate()
        {
            _in.archetypes = _library != null ? _library.archetypes : null;
            double t0 = EditorApplication.timeSinceStartup;
            _layout = WorldLayoutBuilder.BuildBlocking(_seed, _worldSize, _in, out _builder);
            _genMs = (EditorApplication.timeSinceStartup - t0) * 1000.0;
            _bytes = LayoutSerializer.Serialize(_layout).Length;
            if (_focus >= _layout.settlements.Count) _focus = -1;
            Render();
        }

        private void Render()
        {
            if (_layout == null) return;
            var o = WorldMapRenderer.Options.Default;
            o.resolution = _resolution; o.water = _water; o.roads = _roads; o.lots = _lots; o.settlementBounds = _bounds; o.forest = _forest;
            if (_focus >= 0)
            {
                var s = _layout.settlements[_focus];
                float span = Mathf.Max(s.boundsMax.x - s.boundsMin.x, s.boundsMax.y - s.boundsMin.y) + _zoomMargin * 2f;
                var c = (s.boundsMin + s.boundsMax) * 0.5f;
                o.regionMin = c - Vector2.one * span * 0.5f; o.regionSize = span;
                o.resolution = Mathf.Min(_resolution, 1024);
            }
            _regionMin = _focus >= 0 ? o.regionMin : Vector2.one * (-_layout.worldSize * 0.5f);
            _regionSize = _focus >= 0 ? o.regionSize : _layout.worldSize;
            double t0 = EditorApplication.timeSinceStartup;
            if (_tex != null) DestroyImmediate(_tex);
            _tex = WorldMapRenderer.Render(_layout, _in.world, o);
            _renderMs = (EditorApplication.timeSinceStartup - t0) * 1000.0;
            _stats = BuildStats();
            Repaint();
        }

        private string BuildStats()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"Seed {_layout.seed} · hash {LayoutHash.ToHex(_layout.contentHash)} · {_bytes / 1024f:F0} KB · generate {_genMs:F0} ms · render {_renderMs:F0} ms\n");
            if (_builder != null) { sb.Append("Stages: "); foreach (var kv in _builder.StageMs) sb.Append($"{kv.Key} {kv.Value:F0} ms  "); sb.Append('\n'); }
            sb.Append($"Rivers {_layout.rivers.Count} · lakes {_layout.lakes.Count} · roads {_layout.roads.Count}: ");
            var km = new Dictionary<RoadClass, float>();
            foreach (var r in _layout.roads) { km.TryGetValue(r.cls, out float v); for (int i = 1; i < r.points.Count; i++) v += Vector3.Distance(r.points[i], r.points[i - 1]) / 1000f; km[r.cls] = v; }
            foreach (var kv in km) sb.Append($"{kv.Key} {kv.Value:F1} km  ");
            int bridges = 0, culverts = 0;
            foreach (var c in _layout.crossings) if (c.kind == CrossingKind.Bridge) bridges++; else if (c.kind == CrossingKind.Culvert) culverts++;
            sb.Append($"· bridges {bridges}, culverts {culverts}\n");
            var types = new Dictionary<SettlementType, (int n, int lots, int zombies)>();
            var buildings = new Dictionary<string, int>();
            int lots = 0, generated = 0;
            foreach (var s in _layout.settlements)
            {
                types.TryGetValue(s.type, out var t); types[s.type] = (t.n + 1, t.lots + s.lots.Count, t.zombies + s.zombieBudget);
                foreach (var l in s.lots) { lots++; if (l.kind == LotKind.Generated) generated++; buildings.TryGetValue(l.buildingId, out int b); buildings[l.buildingId] = b + 1; }
            }
            sb.Append($"Settlements {_layout.settlements.Count} · lots {lots} ({generated} generated):\n");
            foreach (var kv in types) sb.Append($"  {kv.Key}: {kv.Value.n} sites, {kv.Value.lots} lots, zombie budget {kv.Value.zombies}\n");
            var sorted = new List<KeyValuePair<string, int>>(buildings);
            sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
            sb.Append("Buildings: ");
            foreach (var kv in sorted) sb.Append($"{kv.Key} {kv.Value}  ");
            return sb.ToString();
        }

        private void DrawHover(Rect rect)
        {
            var e = Event.current;
            if (!rect.Contains(e.mousePosition)) return;
            float u = (e.mousePosition.x - rect.x) / rect.width, v = 1f - (e.mousePosition.y - rect.y) / rect.height;
            var world = new Vector2(_regionMin.x + u * _regionSize, _regionMin.y + v * _regionSize);
            string label = $"({world.x:F0}, {world.y:F0})";
            foreach (var s in _layout.settlements)
                if (s.DistanceToBounds(new Vector3(world.x, 0f, world.y)) <= 0f) { label += $"  {s.name} · {s.type} · {s.lots.Count} lots · tier {s.lootTier} · zombies {s.zombieBudget}"; break; }
            var size = EditorStyles.helpBox.CalcSize(new GUIContent(label));
            GUI.Label(new Rect(e.mousePosition.x + 14, e.mousePosition.y + 10, size.x + 8, size.y), label, EditorStyles.helpBox);
            if (e.type == EventType.MouseMove) Repaint();
        }

        private void Export()
        {
            string path = EditorUtility.SaveFilePanel("Export world map", "", $"DeadAlive_World_{_seed}{(_focus >= 0 ? "_" + _layout.settlements[_focus].name : "")}.png", "png");
            if (string.IsNullOrEmpty(path)) return;
            File.WriteAllBytes(path, _tex.EncodeToPNG());
            Debug.Log($"[WorldPreview] Exported {path}");
        }

        private void OnInspectorUpdate() { if (_tex != null) Repaint(); }
    }
}
