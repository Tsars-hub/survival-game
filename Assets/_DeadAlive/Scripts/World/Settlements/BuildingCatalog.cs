using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>Maps building IDs to prefabs. Building prefabs hold static geometry + stable-ID interactables.</summary>
    [CreateAssetMenu(menuName = "Dead Alive/Building Catalog", fileName = "BuildingCatalog")]
    public class BuildingCatalog : ScriptableObject
    {
        public BuildingEntry[] buildings;

        public BuildingEntry Get(string id)
        {
            if (buildings == null) return null;
            foreach (var b in buildings) if (b != null && b.id == id) return b;
            return null;
        }
    }
}
