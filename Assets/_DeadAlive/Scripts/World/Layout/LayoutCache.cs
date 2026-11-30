using System;
using System.IO;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>Client-side cache of downloaded layouts: persistentDataPath/LayoutCache/{hash}.dalayout.</summary>
    public static class LayoutCache
    {
        public const string Extension = ".dalayout";
        public static string Root => Path.Combine(Application.persistentDataPath, "LayoutCache");
        public static string PathFor(ulong hash) => Path.Combine(Root, LayoutHash.ToHex(hash) + Extension);

        /// <summary>Returns the cached layout if present and its hash matches, otherwise null.</summary>
        public static WorldLayout TryLoad(ulong hash)
        {
            string path = PathFor(hash);
            if (!File.Exists(path)) return null;
            var layout = ReadFile(path);
            if (layout != null && layout.contentHash == hash) return layout;
            Debug.LogWarning($"[LayoutCache] Cached layout {LayoutHash.ToHex(hash)} is invalid; deleting.");
            TryDelete(path);
            return null;
        }

        public static void Store(byte[] serialized, ulong hash) => WriteFile(PathFor(hash), serialized);

        public static WorldLayout ReadFile(string path)
        {
            try { return File.Exists(path) ? LayoutSerializer.Deserialize(File.ReadAllBytes(path)) : null; }
            catch (Exception e) { Debug.LogWarning($"[LayoutCache] Read failed '{path}': {e.Message}"); return null; }
        }

        public static void WriteFile(string path, byte[] serialized)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                File.WriteAllBytes(tmp, serialized);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception e) { Debug.LogWarning($"[LayoutCache] Write failed '{path}': {e.Message}"); }
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); } catch { /* ignore */ }
        }
    }
}
