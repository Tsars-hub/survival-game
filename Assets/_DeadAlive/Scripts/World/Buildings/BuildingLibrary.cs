using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>All generated building archetypes and the kit used to assemble them.</summary>
    [CreateAssetMenu(menuName = "Dead Alive/World/Building Library", fileName = "BuildingLibrary")]
    public class BuildingLibrary : ScriptableObject
    {
        public BuildingKit kit;
        public BuildingArchetype[] archetypes;

        public BuildingArchetype Get(string id)
        {
            if (archetypes == null) return null;
            foreach (var a in archetypes) if (a != null && a.id == id) return a;
            return null;
        }
    }
}
