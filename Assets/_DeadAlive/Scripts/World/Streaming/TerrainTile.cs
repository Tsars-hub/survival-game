using DeadAlive.Core;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>One streamed terrain tile: schedules Burst jobs, then builds a Unity Terrain on the main thread.</summary>
    public class TerrainTile
    {
        public enum TileState { Scheduled, Ready, Built }

        public Vector2Int Coord { get; }
        public TileState State { get; private set; }
        public Terrain Terrain { get; private set; }

        private NativeArray<float> _heights;
        private NativeArray<float> _alpha;
        private JobHandle _handle;
        private readonly WorldGenerator _gen;

        public TerrainTile(WorldGenerator gen, Vector2Int coord)
        {
            _gen = gen;
            Coord = coord;
        }

        public void Schedule()
        {
            var s = _gen.Settings;
            int hr = s.heightmapResolution, ar = s.alphamapResolution;
            Vector2 o = _gen.TileOrigin(Coord.x, Coord.y);
            _heights = new NativeArray<float>(hr * hr, Allocator.Persistent);
            _alpha = new NativeArray<float>(ar * ar * TerrainLayerIndex.Count, Allocator.Persistent);

            var hJob = new HeightmapJob
            {
                Params = _gen.Params, Layout = _gen.Native, Origin = new float2(o.x, o.y),
                Resolution = hr, TileSize = s.tileSize, Heights = _heights
            };
            var hHandle = hJob.Schedule(hr * hr, 256);
            var sJob = new SplatmapJob
            {
                Params = _gen.Params, Heights = _heights, Layout = _gen.Native, HeightRes = hr, AlphaRes = ar,
                Origin = new float2(o.x, o.y), TileSize = s.tileSize, Alpha = _alpha
            };
            _handle = sJob.Schedule(ar * ar, 128, hHandle);
            State = TileState.Scheduled;
        }

        public bool IsJobComplete => _handle.IsCompleted;

        /// <summary>Main thread: create TerrainData, apply heights/splat/trees and the GameObject.</summary>
        public void Build(Transform parent, int terrainLayer)
        {
            _handle.Complete();
            var s = _gen.Settings;
            int hr = s.heightmapResolution, ar = s.alphamapResolution;

            var data = new TerrainData { heightmapResolution = hr, alphamapResolution = ar, baseMapResolution = 256 };
            data.size = new Vector3(s.tileSize, s.maxHeight, s.tileSize);

            var heights = new float[hr, hr];
            for (int z = 0; z < hr; z++)
                for (int x = 0; x < hr; x++)
                    heights[z, x] = _heights[z * hr + x];
            data.SetHeights(0, 0, heights);

            if (s.terrainLayers != null && s.terrainLayers.Length >= TerrainLayerIndex.Count)
            {
                data.terrainLayers = s.terrainLayers;
                var alpha = new float[ar, ar, TerrainLayerIndex.Count];
                for (int z = 0; z < ar; z++)
                    for (int x = 0; x < ar; x++)
                    {
                        int b = (z * ar + x) * TerrainLayerIndex.Count;
                        for (int l = 0; l < TerrainLayerIndex.Count; l++) alpha[z, x, l] = _alpha[b + l];
                    }
                data.SetAlphamaps(0, 0, alpha);
            }

            PlaceTrees(data);

            var go = Terrain.CreateTerrainGameObject(data);
            go.name = $"Terrain_{Coord.x}_{Coord.y}";
            go.layer = terrainLayer;
            go.transform.SetParent(parent, false);
            Vector2 o = _gen.TileOrigin(Coord.x, Coord.y);
            go.transform.position = new Vector3(o.x, 0f, o.y);
            Terrain = go.GetComponent<Terrain>();
            Terrain.heightmapPixelError = s.terrainPixelError;
            Terrain.basemapDistance = 400f;
            Terrain.treeDistance = 900f;
            Terrain.treeBillboardDistance = 120f;
            Terrain.drawInstanced = true;
            Terrain.groupingID = 1;
            Terrain.allowAutoConnect = true;
            if (s.terrainMaterial != null) Terrain.materialTemplate = s.terrainMaterial;

            DisposeNative();
            State = TileState.Built;
        }

        private void PlaceTrees(TerrainData data)
        {
            var s = _gen.Settings;
            if (s.treePrefabs == null || s.treePrefabs.Length == 0) return;
            var protos = new TreePrototype[s.treePrefabs.Length];
            for (int i = 0; i < protos.Length; i++) protos[i] = new TreePrototype { prefab = s.treePrefabs[i] };
            data.treePrototypes = protos;

            var rng = new DeterministicRandom(StableHash.Combine(_gen.Seed, Coord.x, Coord.y));
            const float cell = 8f;
            int cells = Mathf.RoundToInt(s.tileSize / cell);
            Vector2 o = _gen.TileOrigin(Coord.x, Coord.y);
            var list = new System.Collections.Generic.List<TreeInstance>(2048);
            for (int cz = 0; cz < cells; cz++)
            {
                for (int cx = 0; cx < cells; cx++)
                {
                    float lx = (cx + rng.Range(0.1f, 0.9f)) * cell, lz = (cz + rng.Range(0.1f, 0.9f)) * cell;
                    float roll = rng.NextFloat();
                    float wx = o.x + lx, wz = o.y + lz;
                    float h = _gen.HeightAt(wx, wz);
                    var biome = TerrainComposer.Biome(_gen.Params, _gen.Native, wx, wz, h);
                    var def = s.GetBiome(biome);
                    if (def == null || roll > def.treeDensity) continue;
                    if (h > 520f || _gen.SlopeAt(wx, wz, 1.5f) > 32f) continue;
                    if (TerrainComposer.Surface(_gen.Native, wx, wz, h).blockTrees) continue;
                    if (_gen.GetSettlementAt(new Vector3(wx, 0, wz), 10f) != null) continue;
                    int proto = def.treePrototypeIndices != null && def.treePrototypeIndices.Length > 0
                        ? def.treePrototypeIndices[rng.Range(0, def.treePrototypeIndices.Length)] : 0;
                    float scale = rng.Range(0.8f, 1.3f);
                    list.Add(new TreeInstance
                    {
                        position = new Vector3(lx / s.tileSize, h / s.maxHeight, lz / s.tileSize),
                        prototypeIndex = Mathf.Clamp(proto, 0, protos.Length - 1),
                        widthScale = scale, heightScale = scale * rng.Range(0.9f, 1.15f),
                        rotation = rng.Range(0f, Mathf.PI * 2f),
                        color = Color.white, lightmapColor = Color.white
                    });
                }
            }
            data.SetTreeInstances(list.ToArray(), true);
        }

public void Destroy()
        {
            if (State == TileState.Scheduled) _handle.Complete();
            DisposeNative();
            if (Terrain != null) Object.Destroy(Terrain.gameObject);
        }

        private void DisposeNative()
        {
            if (_heights.IsCreated) _heights.Dispose();
            if (_alpha.IsCreated) _alpha.Dispose();
        }
    }
}
