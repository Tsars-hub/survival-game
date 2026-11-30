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

            bool rendering = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            if (rendering && s.grassPrefabs != null && s.grassPrefabs.Length >= 2 && _gen.Forest.IsCreated)
            {
                int dr = Mathf.Max(32, s.grassDetailResolution);
                _grassGreen = new NativeArray<int>(dr * dr, Allocator.Persistent);
                _grassDry = new NativeArray<int>(dr * dr, Allocator.Persistent);
                var gJob = new GrassDetailJob
                {
                    Params = _gen.Params, Layout = _gen.Native, Forest = _gen.Forest, Heights = _heights, Alpha = _alpha,
                    HeightRes = hr, AlphaRes = ar, DetailRes = dr, MaxPerCell = s.grassMaxPerCell, TileSize = s.tileSize,
                    MaxHeight = s.maxHeight, Origin = new float2(o.x, o.y), Seed = (uint)(Coord.x * 92821 + Coord.y * 68917 + 1),
                    Green = _grassGreen, Dry = _grassDry
                };
                _handle = gJob.Schedule(dr * dr, 256, _handle);
            }

            if (s.HasSpecies && _gen.Forest.IsCreated)
            {
                _blocked = BuildBlockedBoxes(o, s.tileSize);
                _trees = new NativeList<TreeOut>(4096, Allocator.Persistent);
                var tJob = new TreePlacementJob
                {
                    Params = _gen.Params, Layout = _gen.Native, Forest = _gen.Forest, Heights = _heights, Blocked = _blocked,
                    HeightRes = hr, TileSize = s.tileSize, MaxHeight = s.maxHeight, Origin = new float2(o.x, o.y),
                    Seed = StableHash.Combine(_gen.Seed, Coord.x * 7919 + 13, Coord.y * 104729 + 7), MaxTrees = s.maxTreesPerTile,
                    Output = _trees
                };
                _handle = JobHandle.CombineDependencies(_handle, tJob.Schedule(hHandle));
            }
            State = TileState.Scheduled;
        }

        private NativeList<TreeOut> _trees;
        private NativeArray<float4> _blocked;
        private NativeArray<int> _grassGreen, _grassDry;

        private void ApplyGrass(TerrainData data)
        {
            if (!_grassGreen.IsCreated) return;
            var s = _gen.Settings;
            int dr = Mathf.Max(32, s.grassDetailResolution);
            data.SetDetailResolution(dr, 32);
            var protos = new DetailPrototype[2];
            for (int p = 0; p < 2; p++)
            {
                protos[p] = new DetailPrototype
                {
                    prototype = s.grassPrefabs[p], usePrototypeMesh = true, useInstancing = true,
                    renderMode = DetailRenderMode.VertexLit,
                    minWidth = 0.8f, maxWidth = 1.4f, minHeight = 0.7f, maxHeight = 1.3f, noiseSpread = 0.3f,
                    healthyColor = Color.white, dryColor = new Color(0.9f, 0.88f, 0.8f)
                };
            }
            data.detailPrototypes = protos;
            var green = new int[dr, dr];
            var dry = new int[dr, dr];
            for (int z = 0; z < dr; z++)
                for (int x = 0; x < dr; x++) { green[z, x] = _grassGreen[z * dr + x]; dry[z, x] = _grassDry[z * dr + x]; }
            data.SetDetailLayer(0, 0, 0, green);
            data.SetDetailLayer(0, 0, 1, dry);
        }

        /// <summary>Settlement bounds (+10 m) overlapping this tile; trees never grow inside settlements.</summary>
        private NativeArray<float4> BuildBlockedBoxes(Vector2 origin, float size)
        {
            var list = new System.Collections.Generic.List<float4>();
            foreach (var st in _gen.Settlements)
            {
                var b = new float4(st.boundsMin.x - 10f, st.boundsMin.y - 10f, st.boundsMax.x + 10f, st.boundsMax.y + 10f);
                if (b.z < origin.x || b.w < origin.y || b.x > origin.x + size || b.y > origin.y + size) continue;
                list.Add(b);
            }
            return new NativeArray<float4>(list.ToArray(), Allocator.Persistent);
        }

        /// <summary>Number of trees placed on this tile (after Build).</summary>
        public int TreeCount { get; private set; }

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
            ApplyGrass(data);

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
            Terrain.detailObjectDistance = s.grassDistance;
            Terrain.detailObjectDensity = 1f;
            Terrain.groupingID = 1;
            Terrain.allowAutoConnect = true;
            if (s.terrainMaterial != null) Terrain.materialTemplate = s.terrainMaterial;

            DisposeNative();
            State = TileState.Built;
        }

        private void PlaceTrees(TerrainData data)
        {
            var s = _gen.Settings;
            if (_trees.IsCreated)
            {
                var protos = new TreePrototype[s.treeSpecies.Length];
                for (int i = 0; i < protos.Length; i++) protos[i] = new TreePrototype { prefab = s.treeSpecies[i].prefab };
                data.treePrototypes = protos;
                var arr = new TreeInstance[_trees.Length];
                for (int i = 0; i < arr.Length; i++)
                {
                    var t = _trees[i];
                    arr[i] = new TreeInstance
                    {
                        position = new Vector3(t.position.x, t.position.y, t.position.z), prototypeIndex = t.species,
                        widthScale = t.widthScale, heightScale = t.heightScale, rotation = t.rotation,
                        color = Color.white, lightmapColor = Color.white
                    };
                }
                data.SetTreeInstances(arr, true);
                TreeCount = arr.Length;
                return;
            }
            PlaceTreesLegacy(data);
        }

        private void PlaceTreesLegacy(TerrainData data)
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
            if (_trees.IsCreated) _trees.Dispose();
            if (_grassGreen.IsCreated) _grassGreen.Dispose();
            if (_grassDry.IsCreated) _grassDry.Dispose();
            if (_blocked.IsCreated) _blocked.Dispose();
        }
    }
}
