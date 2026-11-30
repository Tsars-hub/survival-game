using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace DeadAlive.World
{
    /// <summary>
    /// Coarse node grid covering the whole world (default 32 m spacing => 257×257 nodes for 8192 m).
    /// Node (x, z) sits at world (-half + x*cell, -half + z*cell). Pure data, safe to use from worker threads.
    /// </summary>
    public sealed class LayoutGrid
    {
        public readonly int N;          // nodes per side
        public readonly float Cell;     // meters between nodes
        public readonly float Half;     // half world size
        public readonly float[] Height; // natural height (m)
        public readonly float[] Mountain; // mountain mask 0..1
        public readonly float SeaLevel;

        public LayoutGrid(int worldSize, float cell, float seaLevel)
        {
            Cell = cell;
            N = (int)math.round(worldSize / cell) + 1;
            Half = worldSize * 0.5f;
            SeaLevel = seaLevel;
            Height = new float[N * N];
            Mountain = new float[N * N];
        }

        public int Index(int x, int z) => z * N + x;
        public bool InBounds(int x, int z) => x >= 0 && z >= 0 && x < N && z < N;
        public float2 NodePos(int x, int z) => new float2(-Half + x * Cell, -Half + z * Cell);
        public float2 NodePos(int index) => NodePos(index % N, index / N);
        public int2 NodeOf(float2 p) => new int2(math.clamp((int)math.round((p.x + Half) / Cell), 0, N - 1), math.clamp((int)math.round((p.y + Half) / Cell), 0, N - 1));
        public bool IsBorder(int x, int z) => x == 0 || z == 0 || x == N - 1 || z == N - 1;

        /// <summary>Bilinear sample of the natural height grid.</summary>
        public float SampleHeight(float2 p)
        {
            float fx = math.clamp((p.x + Half) / Cell, 0, N - 1.001f), fz = math.clamp((p.y + Half) / Cell, 0, N - 1.001f);
            int x = (int)fx, z = (int)fz;
            float tx = fx - x, tz = fz - z;
            float a = Height[Index(x, z)], b = Height[Index(x + 1, z)], c = Height[Index(x, z + 1)], d = Height[Index(x + 1, z + 1)];
            return math.lerp(math.lerp(a, b, tx), math.lerp(c, d, tx), tz);
        }

        /// <summary>Main thread: samples WorldNoise.NaturalHeight for every node with a Burst job.</summary>
        public static LayoutGrid Build(in WorldGenParams g, int worldSize, float cell)
        {
            var grid = new LayoutGrid(worldSize, cell, g.seaLevel);
            int count = grid.N * grid.N;
            var heights = new NativeArray<float>(count, Allocator.TempJob);
            var mtn = new NativeArray<float>(count, Allocator.TempJob);
            try
            {
                new BaseHeightJob { Params = g, N = grid.N, Cell = cell, Half = grid.Half, Heights = heights, Mountain = mtn }
                    .Schedule(count, 512).Complete();
                heights.CopyTo(grid.Height);
                mtn.CopyTo(grid.Mountain);
            }
            finally
            {
                heights.Dispose();
                mtn.Dispose();
            }
            return grid;
        }
    }

    /// <summary>Samples natural heights on a res×res grid starting at Origin with Cell spacing (pixel centres).</summary>
    [BurstCompile]
    public struct RegionHeightJob : IJobParallelFor
    {
        public WorldGenParams Params;
        public int Res;
        public float2 Origin;
        public float Cell;
        [WriteOnly] public NativeArray<float> Heights;

        public void Execute(int i)
        {
            int x = i % Res, z = i / Res;
            Heights[i] = WorldNoise.NaturalHeight(Params, Origin.x + (x + 0.5f) * Cell, Origin.y + (z + 0.5f) * Cell, out _);
        }

        /// <summary>Main thread helper: returns heights for the region as a managed array.</summary>
        public static float[] Sample(in WorldGenParams g, float2 origin, float cell, int res)
        {
            var native = new NativeArray<float>(res * res, Allocator.TempJob);
            try
            {
                new RegionHeightJob { Params = g, Res = res, Origin = origin, Cell = cell, Heights = native }.Schedule(res * res, 1024).Complete();
                return native.ToArray();
            }
            finally { native.Dispose(); }
        }
    }

    [BurstCompile]
    public struct BaseHeightJob : IJobParallelFor
    {
        public WorldGenParams Params;
        public int N;
        public float Cell, Half;
        [WriteOnly] public NativeArray<float> Heights;
        [WriteOnly] public NativeArray<float> Mountain;

        public void Execute(int i)
        {
            int x = i % N, z = i / N;
            Heights[i] = WorldNoise.NaturalHeight(Params, -Half + x * Cell, -Half + z * Cell, out float m);
            Mountain[i] = m;
        }
    }
}
