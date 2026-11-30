using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace DeadAlive.World
{
    /// <summary>Trail (A12) = 1.5–2.5 m splat-only footpath through forests; terrain is not graded under it.</summary>
    public enum RoadClass : byte { Highway, Secondary, Dirt, Street, Trail }
    public enum CrossingKind : byte { Ford, Culvert, Bridge, Tunnel }
    public enum RiverOutlet : byte { Sea, Lake, River, Sink }
    public enum LotKind : byte { Generated, Prefab }

    /// <summary>River centerline resampled every ~8 m. Arrays are index-aligned. Surface Y decreases downstream.</summary>
    [Serializable]
    public class RiverPath
    {
        public List<float2> points = new List<float2>();
        public List<float> width = new List<float>();
        public List<float> surfaceY = new List<float>();
        public List<float> depth = new List<float>();
        public RiverOutlet outlet;
        /// <summary>Index of the lake or river this one flows into (-1 for sea/sink).</summary>
        public int outletIndex = -1;
    }

    [Serializable]
    public class LakeData
    {
        public List<float2> outline = new List<float2>();
        public float surfaceY;
        public float2 center;
        public float maxDepth;
        public float areaM2;
    }

    /// <summary>Road polyline resampled every ~8 m; Y is the graded road surface height.</summary>
    [Serializable]
    public class RoadPath
    {
        public RoadClass cls;
        public float width;
        public int fromNode = -1, toNode = -1;
        public List<float3> points = new List<float3>();
    }

    [Serializable]
    public struct RoadCrossing
    {
        public CrossingKind kind;
        public int road;
        public int startIdx, endIdx;
        public float deckY;
    }

    /// <summary>Rotated rectangle blended to a fixed height (lots, yards, junction pads).</summary>
    [Serializable]
    public struct FlattenRect
    {
        public float2 center, halfExtents;
        public float yaw, height, falloff;
    }

    /// <summary>Farm field (splat-painted, used by M9 farming).</summary>
    [Serializable]
    public struct FieldRect
    {
        public float2 center, halfExtents;
        public float yaw;
    }

    [Serializable]
    public class PoiPlacement
    {
        public string poiId;
        public float3 position;
        public float yaw;
        public int settlementId = -1;
    }

    [Serializable]
    public class RoadsideProp
    {
        public string propId;
        public float3 position;
        public float yaw;
        public byte kind;
    }

    /// <summary>
    /// Complete, deterministic description of a generated world (everything except per-tile meshes).
    /// Generated once on the server, persisted with the save and streamed to clients.
    /// </summary>
    [Serializable]
    public sealed class WorldLayout
    {
        /// <summary>2 = A12 trails (RoadClass.Trail). Older saved layouts are regenerated from their seed.</summary>
        public const int FormatVersion = 2;

        public int seed;
        public int worldSize;
        public ulong settingsHash;
        /// <summary>Hash of the serialized (uncompressed) payload. Filled by LayoutSerializer.</summary>
        [NonSerialized] public ulong contentHash;

        public List<RiverPath> rivers = new List<RiverPath>();
        public List<LakeData> lakes = new List<LakeData>();
        public List<RoadPath> roads = new List<RoadPath>();
        public List<RoadCrossing> crossings = new List<RoadCrossing>();
        public List<SettlementData> settlements = new List<SettlementData>();
        public List<FlattenRect> flattenRects = new List<FlattenRect>();
        public List<PoiPlacement> pois = new List<PoiPlacement>();
        public List<RoadsideProp> roadside = new List<RoadsideProp>();
    }
}
