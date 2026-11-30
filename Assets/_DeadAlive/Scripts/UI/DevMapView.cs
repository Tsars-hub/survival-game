using DeadAlive.Core;
using DeadAlive.Gameplay.Player;
using DeadAlive.World;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadAlive.UI
{
    /// <summary>
    /// Development-only world map (M): renders the current <see cref="WorldLayout"/> once per layout hash and shows
    /// the local player and the settlement under the mouse. Disabled in release builds.
    /// </summary>
    public sealed class DevMapView
    {
        public static bool Enabled => Application.isEditor || Debug.isDebugBuild;

        private readonly VisualElement _overlay, _image, _marker;
        private readonly Label _info;
        private Texture2D _texture;
        private ulong _textureHash;
        private Vector2 _mouseLocal = new Vector2(-1, -1);

        public bool IsOpen { get; private set; }

        public DevMapView(VisualElement root)
        {
            _overlay = root.Q("mapOverlay");
            _image = root.Q("mapImage");
            _marker = root.Q("mapMarker");
            _info = root.Q<Label>("mapInfo");
            _image?.RegisterCallback<PointerMoveEvent>(e => _mouseLocal = e.localPosition);
            _image?.RegisterCallback<PointerLeaveEvent>(e => _mouseLocal = new Vector2(-1, -1));
        }

        public void Dispose()
        {
            if (_texture != null) Object.Destroy(_texture);
        }

        public void SetOpen(bool open)
        {
            if (!Enabled || _overlay == null) open = false;
            if (IsOpen == open) return;
            var gen = Services.Get<WorldGenerator>();
            if (open && (gen == null || !gen.IsInitialized || gen.Layout == null)) return;
            IsOpen = open;
            _overlay.EnableInClassList("hidden", !open);
            if (open) { EnsureTexture(gen); UiFocus.Push(); }
            else UiFocus.Pop();
        }

        private void EnsureTexture(WorldGenerator gen)
        {
            if (_texture != null && _textureHash == gen.Layout.contentHash) return;
            if (_texture != null) Object.Destroy(_texture);
            var o = WorldMapRenderer.Options.Default;
            o.resolution = 1024;
            _texture = WorldMapRenderer.Render(gen.Layout, gen.Settings, o);
            _textureHash = gen.Layout.contentHash;
            _image.style.backgroundImage = new StyleBackground(_texture);
        }

        public void Tick()
        {
            if (!IsOpen) return;
            var gen = Services.Get<WorldGenerator>();
            if (gen == null || !gen.IsInitialized) return;
            float size = gen.WorldSize, half = size * 0.5f;
            var rect = _image.contentRect;
            if (rect.width <= 0f) return;
            var player = PlayerCharacter.Local;
            string text = "";
            if (player != null)
            {
                var p = player.transform.position;
                _marker.style.left = (p.x + half) / size * rect.width;
                _marker.style.top = (1f - (p.z + half) / size) * rect.height;
                var here = gen.GetSettlementAt(p, 0f);
                text = $"You: ({p.x:F0}, {p.z:F0}){(here != null ? "  ·  " + here.name : "")}";
            }
            if (_mouseLocal.x >= 0f)
            {
                var w = new Vector3(_mouseLocal.x / rect.width * size - half, 0f, (1f - _mouseLocal.y / rect.height) * size - half);
                var s = gen.GetSettlementAt(w, 0f);
                text += $"     Cursor: ({w.x:F0}, {w.z:F0}){(s != null ? $"  ·  {s.name} ({s.type}, {s.lots.Count} buildings, tier {s.lootTier})" : "")}";
            }
            _info.text = text;
        }
    }
}
