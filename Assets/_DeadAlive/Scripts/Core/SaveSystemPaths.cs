using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DeadAlive.Core
{
    public static class SaveSystemPaths
    {
        public static string WorldsRoot => Path.Combine(Application.persistentDataPath, "Worlds");
        public static string WorldDir(string worldName) => Path.Combine(WorldsRoot, Sanitize(worldName));
        public static string WorldFile(string worldName) => Path.Combine(WorldDir(worldName), "world.json");
        public static string PlayersDir(string worldName) => Path.Combine(WorldDir(worldName), "players");
        public static bool WorldExists(string worldName) => File.Exists(WorldFile(worldName));

        public static List<string> ListWorlds()
        {
            var list = new List<string>();
            if (!Directory.Exists(WorldsRoot)) return list;
            foreach (var d in Directory.GetDirectories(WorldsRoot))
                if (File.Exists(Path.Combine(d, "world.json"))) list.Add(Path.GetFileName(d));
            return list;
        }

        public static bool DeleteWorld(string worldName)
        {
            string dir = WorldDir(worldName);
            if (!Directory.Exists(dir)) return false;
            try { Directory.Delete(dir, true); return true; }
            catch (System.Exception e) { Debug.LogError($"[SaveSystem] Could not delete world '{worldName}': {e.Message}"); return false; }
        }

        public static string Sanitize(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "World";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Trim();
        }
    }
}
