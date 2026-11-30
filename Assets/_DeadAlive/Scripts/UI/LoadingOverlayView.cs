using DeadAlive.Core;
using DeadAlive.Gameplay.Player;
using DeadAlive.World;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadAlive.UI
{
    /// <summary>
    /// Full-screen loading panel shown when the world scene starts. Shows layout generation / download progress,
    /// then waits until the local player exists and the terrain under them is built.
    /// </summary>
    public sealed class LoadingOverlayView
    {
        private readonly VisualElement _overlay, _fill;
        private readonly Label _stage;
        private string _stageText = "Connecting...";
        private float _progress;
        private bool _layoutDone, _visible = true;
        private WorldStreamer _streamer;

        public bool IsVisible => _visible;

        public LoadingOverlayView(VisualElement root)
        {
            _overlay = root.Q("loadingOverlay");
            _fill = root.Q("loadingFill");
            _stage = root.Q<Label>("loadingStage");
            GameEvents.LayoutProgress += OnLayoutProgress;
            Apply();
        }

        public void Dispose() => GameEvents.LayoutProgress -= OnLayoutProgress;

        private void OnLayoutProgress(string stage, float p, bool download)
        {
            if (stage == "Ready") { _layoutDone = true; return; }
            _stageText = download ? $"Downloading world layout... {Mathf.RoundToInt(p * 100f)}%" : $"Generating world: {stage}...";
            _progress = p;
        }

        public void Tick()
        {
            if (!_visible || _overlay == null) return;
            var gen = Services.Get<WorldGenerator>();
            bool worldReady = _layoutDone || (gen != null && gen.IsInitialized);
            var player = PlayerCharacter.Local;
            if (worldReady)
            {
                _streamer ??= Services.Get<WorldStreamer>();
                if (player == null) { _stageText = "Spawning survivor..."; _progress = 0.9f; }
                else if (_streamer != null && !_streamer.IsReadyAt(player.transform.position)) { _stageText = "Generating terrain..."; _progress = 0.95f; }
                else { Hide(); return; }
            }
            Apply();
        }

        private void Apply()
        {
            if (_stage != null) _stage.text = _stageText;
            if (_fill != null) _fill.style.width = Length.Percent(Mathf.Clamp01(_progress) * 100f);
        }

        private void Hide()
        {
            _visible = false;
            _overlay.AddToClassList("hidden");
        }
    }
}
