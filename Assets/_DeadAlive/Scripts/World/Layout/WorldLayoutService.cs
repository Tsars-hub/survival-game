using System;
using System.IO;
using System.Threading.Tasks;
using DeadAlive.Core;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Server: provides the world layout. Loads <c>Worlds/{name}/layout.dalayout</c> when it exists (so existing
    /// worlds keep their layout after generator updates); otherwise generates it on a worker thread and saves it.
    /// </summary>
    public sealed class WorldLayoutService
    {
        public const string FileName = "layout.dalayout";

        public WorldLayout Layout { get; private set; }
        public byte[] Bytes { get; private set; }
        public ulong Hash { get; private set; }
        public bool IsReady { get; private set; }
        public bool Failed { get; private set; }
        /// <summary>True when the layout was freshly generated for a world that already had a save (e.g. an M1 world).</summary>
        public bool GeneratedForExistingWorld { get; private set; }
        public string Stage => _stage;
        public float Progress => _progress;

        private volatile string _stage = "Waiting";
        private volatile float _progress;
        private Task<(WorldLayout layout, byte[] bytes)> _task;
        private string _path;
        private WorldLayoutBuilder _builder;

        public static string PathFor(string worldName) => Path.Combine(SaveSystemPaths.WorldDir(worldName), FileName);

        /// <summary>Main thread. Starts loading or generating; poll with <see cref="Poll"/>.</summary>
        public void Start(WorldGenerator generator, int seed, int worldSize, string worldName, bool persist)
        {
            _path = persist ? PathFor(worldName) : null;
            if (_path != null && File.Exists(_path))
            {
                var loaded = LayoutCache.ReadFile(_path);
                if (loaded != null && loaded.seed == seed && loaded.worldSize == worldSize)
                {
                    Finish(loaded, File.ReadAllBytes(_path), false);
                    Debug.Log($"[WorldLayoutService] Loaded saved layout {LayoutHash.ToHex(Hash)} ({Bytes.Length / 1024f:F0} KB).");
                    return;
                }
                Debug.LogWarning("[WorldLayoutService] Saved layout is invalid or from another seed/format; regenerating.");
            }
            GeneratedForExistingWorld = persist && SaveSystemPaths.WorldExists(worldName);

            var inputs = generator.CreateInputs();
            if (!inputs.IsValid) { Failed = true; Debug.LogError("[WorldLayoutService] Missing layout inputs on the WorldGenerator."); return; }
            _stage = "Preparing";
            _builder = new WorldLayoutBuilder(seed, worldSize, inputs);
            _builder.Prepare(); // Burst grid job + settings hash (main thread)
            var builder = _builder;
            _task = Task.Run(() =>
            {
                var layout = builder.Run((s, p) => { _stage = s; _progress = p; });
                _stage = "Compressing";
                var bytes = LayoutSerializer.Serialize(layout);
                return (layout, bytes);
            });
        }

        /// <summary>Main thread. Returns true once the layout is available.</summary>
        public bool Poll()
        {
            if (IsReady || Failed) return IsReady;
            if (_task == null || !_task.IsCompleted) return false;
            if (_task.IsFaulted)
            {
                Failed = true;
                Debug.LogError($"[WorldLayoutService] Layout generation failed: {_task.Exception?.GetBaseException()}");
                return false;
            }
            var (layout, bytes) = _task.Result;
            Finish(layout, bytes, true);
            var sb = new System.Text.StringBuilder();
            foreach (var kv in _builder.StageMs) sb.Append(kv.Key).Append(' ').Append(kv.Value.ToString("F0")).Append(" ms, ");
            Debug.Log($"[WorldLayoutService] Generated layout {LayoutHash.ToHex(Hash)} ({bytes.Length / 1024f:F0} KB): {sb}");
            foreach (var w in _builder.Warnings) Debug.LogWarning("[WorldLayoutService] " + w);
            return true;
        }

        private void Finish(WorldLayout layout, byte[] bytes, bool save)
        {
            Layout = layout;
            Bytes = bytes;
            Hash = layout.contentHash;
            _stage = "Ready"; _progress = 1f;
            if (save && _path != null) LayoutCache.WriteFile(_path, bytes);
            LayoutCache.Store(bytes, Hash); // a host's own client path and future joins reuse it
            IsReady = true;
        }
    }
}
