using System.Collections.Generic;
using DeadAlive.Core;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>A building choice for a lot.</summary>
    public struct BuildingChoice
    {
        public string id;
        public LotKind kind;
        public Vector2 footprint;   // x = frontage width, y = depth
        public float zombieWeight;
    }

    /// <summary>
    /// Picks buildings for lots by zone. Candidates come from the prefab <see cref="BuildingCatalog"/> and (A7) from
    /// generated building archetypes. Read-only data, safe on worker threads.
    /// </summary>
    public sealed class BuildingPicker
    {
        private struct Candidate { public BuildingChoice choice; public BuildingZone zones; public float weight; }
        private readonly List<Candidate> _candidates = new List<Candidate>();

        public BuildingPicker(BuildingCatalog catalog, IEnumerable<BuildingArchetype> archetypes = null)
        {
            if (catalog != null && catalog.buildings != null)
                foreach (var b in catalog.buildings)
                {
                    if (b == null || string.IsNullOrEmpty(b.id)) continue;
                    _candidates.Add(new Candidate
                    {
                        choice = new BuildingChoice { id = b.id, kind = LotKind.Prefab, footprint = b.footprint, zombieWeight = b.zombieWeight },
                        zones = b.zones, weight = b.weight
                    });
                }
            if (archetypes != null)
                foreach (var a in archetypes)
                {
                    if (a == null || string.IsNullOrEmpty(a.id)) continue;
                    _candidates.Add(new Candidate
                    {
                        choice = new BuildingChoice { id = a.id, kind = LotKind.Generated, footprint = a.MaxFootprint, zombieWeight = a.zombieWeight },
                        zones = a.zones, weight = a.spawnWeight
                    });
                }
        }

        public bool HasAny => _candidates.Count > 0;

        /// <summary>Weighted pick among candidates allowed in <paramref name="zone"/> that fit within maxSize.</summary>
        public bool TryPick(BuildingZone zone, Vector2 maxSize, ref DeterministicRandom rng, out BuildingChoice choice)
        {
            float total = 0f;
            foreach (var c in _candidates) if (Fits(c, zone, maxSize)) total += c.weight;
            choice = default;
            if (total <= 0f) return false;
            float r = rng.NextFloat() * total;
            foreach (var c in _candidates)
            {
                if (!Fits(c, zone, maxSize)) continue;
                r -= c.weight;
                if (r <= 0f) { choice = c.choice; return true; }
            }
            foreach (var c in _candidates) if (Fits(c, zone, maxSize)) { choice = c.choice; return true; }
            return false;
        }

        /// <summary>Exact lookup by id (required sets); ignores zones and weights.</summary>
        public bool TryGet(string id, out BuildingChoice choice)
        {
            foreach (var c in _candidates) if (c.choice.id == id) { choice = c.choice; return true; }
            choice = default;
            return false;
        }

        private static bool Fits(in Candidate c, BuildingZone zone, Vector2 maxSize) =>
            (c.zones & zone) != 0 && c.weight > 0f && c.choice.footprint.x <= maxSize.x && c.choice.footprint.y <= maxSize.y;
    }
}
