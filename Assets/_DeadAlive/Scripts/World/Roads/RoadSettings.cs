using System;
using UnityEngine;

namespace DeadAlive.World
{
    [Serializable]
    public struct RoadClassSpec
    {
        [Tooltip("Paved width in meters.")] public float width;
        [Tooltip("Terrain blend distance beyond the road edge.")] public float shoulder;
        [Tooltip("Maximum graded slope (rise/run).")] public float maxGrade;
        [Tooltip("Generate a ribbon mesh (false = splat-only dirt track).")] public bool mesh;
    }

    [CreateAssetMenu(menuName = "Dead Alive/World/Road Settings", fileName = "RoadSettings")]
    public class RoadSettings : ScriptableObject
    {
        [Header("Classes (Highway, Secondary, Dirt, Street)")]
        public RoadClassSpec highway = new RoadClassSpec { width = 10f, shoulder = 10f, maxGrade = 0.07f, mesh = true };
        public RoadClassSpec secondary = new RoadClassSpec { width = 7f, shoulder = 8f, maxGrade = 0.10f, mesh = true };
        public RoadClassSpec dirt = new RoadClassSpec { width = 4.5f, shoulder = 5f, maxGrade = 0.14f, mesh = false };
        public RoadClassSpec street = new RoadClassSpec { width = 7f, shoulder = 4f, maxGrade = 0.12f, mesh = true };
        [Tooltip("Footpaths through forests (A12): splat-only, terrain not graded.")]
        public RoadClassSpec trail = new RoadClassSpec { width = 2f, shoulder = 1.5f, maxGrade = 0.35f, mesh = false };

        [Header("Trails (A12)")]
        [Tooltip("Max distance (m) from a remote site to its trail partner.")] public float trailMaxLink = 1700f;
        [Tooltip("Share of nearby hamlet pairs that also get a forest trail.")] [Range(0f, 1f)] public float trailHamletPairShare = 0.3f;
        [Tooltip("Max hamlet-to-hamlet trail length (m).")] public float trailHamletMaxLink = 1800f;
        [Tooltip("Slope penalty for trails (much more tolerant than roads).")] public float trailSlopePenalty = 60f;

        [Header("Pathfinding cost")]
        [Tooltip("Slope penalty factor: cost *= 1 + k * slope².")] public float slopePenalty = 900f;
        [Tooltip("Slope (rise/run) above which a cell is avoided almost entirely.")] public float maxCellSlope = 0.35f;
        [Tooltip("Extra cost per meter of river width when crossing.")] public float bridgeCostPerMeter = 60f;
        [Tooltip("Rivers wider than this need a bridge; narrower ones are forded/culverted.")] public float fordMaxWidth = 4f;
        [Tooltip("Cost multiplier for reusing a cell that already carries a road.")] [Range(0.05f, 1f)] public float reuseDiscount = 0.4f;
        [Tooltip("Penalty for each 45° turn (meters of equivalent length).")] public float turnPenalty = 12f;
        [Tooltip("Extra Relative-Neighborhood edges added to the highway MST (fraction of MST edges).")] [Range(0f, 1f)] public float extraHighwayEdges = 0.2f;

        [Header("Geometry")]
        [Tooltip("Resample spacing of road centerlines (m).")] public float resampleSpacing = 8f;
        [Range(0, 4)] public int smoothingIterations = 3;
        [Tooltip("Ribbon mesh height above the graded terrain.")] public float meshLift = 0.12f;
        public Material asphaltMaterial;
        public Material bridgeMaterial;

        public RoadClassSpec Spec(RoadClass c) => c switch
        {
            RoadClass.Highway => highway,
            RoadClass.Secondary => secondary,
            RoadClass.Dirt => dirt,
            RoadClass.Trail => trail,
            _ => street
        };

        public float ShoulderFor(RoadClass c) => Spec(c).shoulder;

        public static float DefaultShoulder(RoadClass c) => c switch
        {
            RoadClass.Highway => 10f,
            RoadClass.Secondary => 8f,
            RoadClass.Dirt => 5f,
            RoadClass.Trail => 1.5f,
            _ => 4f
        };
    }
}
