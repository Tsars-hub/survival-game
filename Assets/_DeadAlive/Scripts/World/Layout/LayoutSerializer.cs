using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>64-bit FNV-1a, stable across platforms. Used to identify layout payloads.</summary>
    public static class LayoutHash
    {
        public static ulong Fnv1a64(byte[] data, int offset, int count)
        {
            unchecked
            {
                ulong h = 14695981039346656037UL;
                for (int i = offset; i < offset + count; i++) { h ^= data[i]; h *= 1099511628211UL; }
                return h == 0 ? 1UL : h;
            }
        }

        public static ulong Fnv1a64(byte[] data) => Fnv1a64(data, 0, data.Length);
        public static string ToHex(ulong h) => h.ToString("X16");
    }

    /// <summary>
    /// Binary serialization of <see cref="WorldLayout"/>. Format:
    /// [magic "DALY"][int formatVersion][int rawLength][deflate(raw)]. The content hash covers the raw payload.
    /// Field order is explicit – bump <see cref="WorldLayout.FormatVersion"/> when changing it.
    /// </summary>
    public static class LayoutSerializer
    {
        private const uint Magic = 0x594C4144; // "DALY"

        public static byte[] Serialize(WorldLayout layout)
        {
            byte[] raw = SerializeRaw(layout);
            layout.contentHash = LayoutHash.Fnv1a64(raw);
            using var ms = new MemoryStream(raw.Length / 3 + 64);
            using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
            {
                bw.Write(Magic);
                bw.Write(WorldLayout.FormatVersion);
                bw.Write(raw.Length);
            }
            using (var deflate = new DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                deflate.Write(raw, 0, raw.Length);
            return ms.ToArray();
        }

        /// <summary>Returns null (and logs) if the data is invalid or from another format version.</summary>
        public static WorldLayout Deserialize(byte[] data)
        {
            if (data == null || data.Length < 12) return null;
            try
            {
                using var ms = new MemoryStream(data);
                using var br = new BinaryReader(ms);
                if (br.ReadUInt32() != Magic) { Debug.LogWarning("[LayoutSerializer] Bad magic."); return null; }
                int version = br.ReadInt32();
                if (version != WorldLayout.FormatVersion) { Debug.LogWarning($"[LayoutSerializer] Format {version} != {WorldLayout.FormatVersion}."); return null; }
                int rawLength = br.ReadInt32();
                var raw = new byte[rawLength];
                using (var deflate = new DeflateStream(ms, CompressionMode.Decompress, true))
                {
                    int read = 0;
                    while (read < rawLength)
                    {
                        int n = deflate.Read(raw, read, rawLength - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read != rawLength) { Debug.LogWarning("[LayoutSerializer] Truncated payload."); return null; }
                }
                var layout = DeserializeRaw(raw);
                layout.contentHash = LayoutHash.Fnv1a64(raw);
                return layout;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LayoutSerializer] Failed to read layout: {e.Message}");
                return null;
            }
        }

        #region Raw writer
        public static byte[] SerializeRaw(WorldLayout l)
        {
            using var ms = new MemoryStream(64 * 1024);
            using var w = new BinaryWriter(ms);
            w.Write(l.seed); w.Write(l.worldSize); w.Write(l.settingsHash);

            w.Write(l.rivers.Count);
            foreach (var r in l.rivers)
            {
                W(w, r.points); WF(w, r.width); WF(w, r.surfaceY); WF(w, r.depth);
                w.Write((byte)r.outlet); w.Write(r.outletIndex);
            }
            w.Write(l.lakes.Count);
            foreach (var k in l.lakes) { W(w, k.outline); w.Write(k.surfaceY); W(w, k.center); w.Write(k.maxDepth); w.Write(k.areaM2); }

            w.Write(l.roads.Count);
            foreach (var r in l.roads)
            {
                w.Write((byte)r.cls); w.Write(r.width); w.Write(r.fromNode); w.Write(r.toNode);
                w.Write(r.points.Count); foreach (var p in r.points) W(w, p);
            }
            w.Write(l.crossings.Count);
            foreach (var c in l.crossings) { w.Write((byte)c.kind); w.Write(c.road); w.Write(c.startIdx); w.Write(c.endIdx); w.Write(c.deckY); }

            w.Write(l.settlements.Count);
            foreach (var s in l.settlements) WriteSettlement(w, s);

            w.Write(l.flattenRects.Count);
            foreach (var f in l.flattenRects) { W(w, f.center); W(w, f.halfExtents); w.Write(f.yaw); w.Write(f.height); w.Write(f.falloff); }

            w.Write(l.pois.Count);
            foreach (var p in l.pois) { WS(w, p.poiId); W(w, p.position); w.Write(p.yaw); w.Write(p.settlementId); }
            w.Write(l.roadside.Count);
            foreach (var p in l.roadside) { WS(w, p.propId); W(w, p.position); w.Write(p.yaw); w.Write(p.kind); }
            w.Flush();
            return ms.ToArray();
        }

        private static void WriteSettlement(BinaryWriter w, SettlementData s)
        {
            w.Write(s.id); WS(w, s.name); w.Write((byte)s.type);
            W(w, s.center); w.Write(s.radius); w.Write(s.lootTier); w.Write(s.zombieBudget);
            W(w, s.boundsMin); W(w, s.boundsMax); w.Write(s.yaw);
            w.Write(s.lots.Count);
            foreach (var lot in s.lots)
            {
                WS(w, lot.buildingId); W(w, lot.position); w.Write(lot.yaw); W(w, lot.size); w.Write(lot.seed); w.Write((byte)lot.kind);
            }
            w.Write(s.entrances.Count); foreach (var e in s.entrances) W(w, e);
            w.Write(s.fields.Count); foreach (var f in s.fields) { W(w, f.center); W(w, f.halfExtents); w.Write(f.yaw); }
        }

        private static void W(BinaryWriter w, float2 v) { w.Write(v.x); w.Write(v.y); }
        private static void W(BinaryWriter w, float3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        private static void W(BinaryWriter w, Vector2 v) { w.Write(v.x); w.Write(v.y); }
        private static void W(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        private static void W(BinaryWriter w, List<float2> list) { w.Write(list.Count); foreach (var v in list) W(w, v); }
        private static void WF(BinaryWriter w, List<float> list) { w.Write(list.Count); foreach (var v in list) w.Write(v); }
        private static void WS(BinaryWriter w, string s) => w.Write(s ?? string.Empty);
        #endregion

        #region Raw reader
        public static WorldLayout DeserializeRaw(byte[] raw)
        {
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            var l = new WorldLayout { seed = r.ReadInt32(), worldSize = r.ReadInt32(), settingsHash = r.ReadUInt64() };

            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var rv = new RiverPath { points = RL2(r), width = RLF(r), surfaceY = RLF(r), depth = RLF(r) };
                rv.outlet = (RiverOutlet)r.ReadByte(); rv.outletIndex = r.ReadInt32();
                l.rivers.Add(rv);
            }
            n = r.ReadInt32();
            for (int i = 0; i < n; i++)
                l.lakes.Add(new LakeData { outline = RL2(r), surfaceY = r.ReadSingle(), center = R2(r), maxDepth = r.ReadSingle(), areaM2 = r.ReadSingle() });

            n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var rd = new RoadPath { cls = (RoadClass)r.ReadByte(), width = r.ReadSingle(), fromNode = r.ReadInt32(), toNode = r.ReadInt32() };
                int pc = r.ReadInt32();
                rd.points.Capacity = pc;
                for (int k = 0; k < pc; k++) rd.points.Add(R3(r));
                l.roads.Add(rd);
            }
            n = r.ReadInt32();
            for (int i = 0; i < n; i++)
                l.crossings.Add(new RoadCrossing { kind = (CrossingKind)r.ReadByte(), road = r.ReadInt32(), startIdx = r.ReadInt32(), endIdx = r.ReadInt32(), deckY = r.ReadSingle() });

            n = r.ReadInt32();
            for (int i = 0; i < n; i++) l.settlements.Add(ReadSettlement(r));

            n = r.ReadInt32();
            for (int i = 0; i < n; i++)
                l.flattenRects.Add(new FlattenRect { center = R2(r), halfExtents = R2(r), yaw = r.ReadSingle(), height = r.ReadSingle(), falloff = r.ReadSingle() });

            n = r.ReadInt32();
            for (int i = 0; i < n; i++)
                l.pois.Add(new PoiPlacement { poiId = r.ReadString(), position = R3(r), yaw = r.ReadSingle(), settlementId = r.ReadInt32() });
            n = r.ReadInt32();
            for (int i = 0; i < n; i++)
                l.roadside.Add(new RoadsideProp { propId = r.ReadString(), position = R3(r), yaw = r.ReadSingle(), kind = r.ReadByte() });
            return l;
        }

        private static SettlementData ReadSettlement(BinaryReader r)
        {
            var s = new SettlementData
            {
                id = r.ReadInt32(), name = r.ReadString(), type = (SettlementType)r.ReadByte(),
                center = RV3(r), radius = r.ReadSingle(), lootTier = r.ReadInt32(), zombieBudget = r.ReadInt32(),
                boundsMin = RV2(r), boundsMax = RV2(r), yaw = r.ReadSingle()
            };
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
                s.lots.Add(new LotData { buildingId = r.ReadString(), position = RV3(r), yaw = r.ReadSingle(), size = RV2(r), seed = r.ReadUInt32(), kind = (LotKind)r.ReadByte() });
            n = r.ReadInt32();
            for (int i = 0; i < n; i++) s.entrances.Add(RV2(r));
            n = r.ReadInt32();
            for (int i = 0; i < n; i++) s.fields.Add(new FieldRect { center = R2(r), halfExtents = R2(r), yaw = r.ReadSingle() });
            return s;
        }

        private static float2 R2(BinaryReader r) => new float2(r.ReadSingle(), r.ReadSingle());
        private static float3 R3(BinaryReader r) => new float3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        private static Vector2 RV2(BinaryReader r) => new Vector2(r.ReadSingle(), r.ReadSingle());
        private static Vector3 RV3(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        private static List<float2> RL2(BinaryReader r) { int n = r.ReadInt32(); var l = new List<float2>(n); for (int i = 0; i < n; i++) l.Add(R2(r)); return l; }
        private static List<float> RLF(BinaryReader r) { int n = r.ReadInt32(); var l = new List<float>(n); for (int i = 0; i < n; i++) l.Add(r.ReadSingle()); return l; }
        #endregion
    }
}
