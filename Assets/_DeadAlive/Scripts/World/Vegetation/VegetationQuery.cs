using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Vegetation queries for AI perception and stealth. Uses the deterministic canopy density function instead of
    /// raycasting against trees/bushes, so results are identical on server and clients and cost no physics queries.
    /// </summary>
    public static class VegetationQuery
    {
        /// <summary>Effective blocking width (m) of trunks, low branches and undergrowth per tree.</summary>
        public const float EffectiveWidth = 0.9f;
        public const float SampleStep = 4f;

        /// <summary>
        /// Fraction (0..1) of a sight line that is not blocked by vegetation between two points.
        /// 1 = open ground. Dense forest (400 trees/ha) ≈ 0.7 at 10 m, 0.34 at 30 m.
        /// </summary>
        public static float SightVisibility(WorldGenerator gen, Vector3 from, Vector3 to)
        {
            if (gen == null || !gen.IsInitialized) return 1f;
            return SightVisibility(gen.Params, gen.Native, gen.Forest, from, to);
        }

        /// <summary>Same as above on raw native data (tests, tools).</summary>
        public static float SightVisibility(in WorldGenParams g, in LayoutNative l, in ForestNative f, Vector3 from, Vector3 to)
        {
            if (!f.IsCreated) return 1f;
            Vector2 a = new Vector2(from.x, from.z), b = new Vector2(to.x, to.z);
            float len = Vector2.Distance(a, b);
            if (len < 3f) return 1f;
            int steps = Mathf.Max(1, Mathf.CeilToInt(len / SampleStep));
            float step = len / steps, opticalDepth = 0f;
            for (int i = 0; i < steps; i++)
            {
                // Sample segment midpoints; the observer's and target's own cells count half.
                float t = (i + 0.5f) / steps;
                Vector2 p = Vector2.Lerp(a, b, t);
                float h = TerrainComposer.Height(g, l, p.x, p.y);
                float trees = TerrainComposer.Surface(l, p.x, p.y, h).blockTrees ? 0f : TerrainComposer.ForestDensityAt(g, l, f, p.x, p.y, h);
                float weight = (i == 0 || i == steps - 1) ? 0.5f : 1f;
                opticalDepth += trees / 10000f * EffectiveWidth * step * weight;
            }
            return Mathf.Exp(-opticalDepth);
        }
    }
}
