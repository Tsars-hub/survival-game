using UnityEngine;

namespace DeadAlive.World
{
    [CreateAssetMenu(menuName = "Dead Alive/World/Hydrology Settings", fileName = "HydrologySettings")]
    public class HydrologySettings : ScriptableObject
    {
        [Header("Grid")]
        [Tooltip("Spacing of the coarse layout grid in meters.")] public float cellSize = 32f;
        [Tooltip("Priority-flood epsilon (m) that guarantees drainage across filled depressions.")] public float floodEpsilon = 0.01f;

        [Header("Rivers")]
        [Tooltip("Upstream catchment (km²) at which a stream starts.")] public float streamThresholdKm2 = 0.7f;
        [Tooltip("River width (m) per sqrt(km² catchment).")] public float widthPerSqrtKm2 = 2.4f;
        public float minWidth = 2.5f;
        public float maxWidth = 28f;
        [Tooltip("Channel depth as a fraction of width.")] public float depthPerWidth = 0.16f;
        public float minDepth = 0.8f;
        public float maxDepth = 3.5f;
        [Tooltip("Bank blend distance beyond the channel edge, as a multiple of the half width.")] public float bankFactor = 1.6f;
        public float minBankWidth = 4f;
        [Tooltip("Rivers shorter than this are dropped (except lake outflows).")] public float minRiverLength = 450f;
        [Tooltip("Water surface sits this far below the surrounding natural terrain.")] public float surfaceBelowTerrain = 0.6f;
        [Tooltip("Minimum surface drop per meter downstream.")] public float minSurfaceSlope = 0.0004f;
        [Tooltip("Resample spacing of river centerlines (m).")] public float resampleSpacing = 8f;
        [Range(0, 4)] public int smoothingIterations = 3;

        [Header("Lakes")]
        [Tooltip("Minimum depth (m) of a filled depression to become a lake.")] public float lakeMinDepth = 5f;
        [Tooltip("Minimum lake surface area (km²).")] public float lakeMinAreaKm2 = 0.06f;
        [Tooltip("Depressions larger than this (km²) are not turned into lakes (avoids flooding whole valleys).")] public float lakeMaxAreaKm2 = 1.2f;
        [Tooltip("Maximum number of lakes; the largest/deepest candidates win.")] public int maxLakes = 9;
    }
}
