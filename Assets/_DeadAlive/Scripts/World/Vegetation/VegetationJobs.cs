using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace DeadAlive.World
{
    /// <summary>One placed tree in tile-normalised coordinates (ready for a TreeInstance).</summary>
    public struct TreeOut
    {
        public float3 position;   // 0..1 in tile space (y = height / maxHeight)
        public int species;
        public float widthScale, heightScale, rotation;
        public byte sizeClass;
    }

    /// <summary>Shared helpers for sampling a tile heightmap (normalised heights, row = z).</summary>
    public static class TileSampling
    {
        public static float Height(in NativeArray<float> heights, int res, float tileSize, float maxHeight, float lx, float lz)
        {
            float u = math.clamp(lx / tileSize, 0f, 1f) * (res - 1), v = math.clamp(lz / tileSize, 0f, 1f) * (res - 1);
            int x0 = math.min((int)u, res - 2), z0 = math.min((int)v, res - 2);
            float fx = u - x0, fz = v - z0;
            float a = heights[z0 * res + x0], b = heights[z0 * res + x0 + 1];
            float c = heights[(z0 + 1) * res + x0], d = heights[(z0 + 1) * res + x0 + 1];
            return math.lerp(math.lerp(a, b, fx), math.lerp(c, d, fx), fz) * maxHeight;
        }

        /// <summary>Slope in degrees from central differences on the heightmap.</summary>
        public static float SlopeDeg(in NativeArray<float> heights, int res, float tileSize, float maxHeight, float lx, float lz)
        {
            float step = tileSize / (res - 1);
            float hx = Height(heights, res, tileSize, maxHeight, lx + step, lz) - Height(heights, res, tileSize, maxHeight, lx - step, lz);
            float hz = Height(heights, res, tileSize, maxHeight, lx, lz + step) - Height(heights, res, tileSize, maxHeight, lx, lz - step);
            return math.degrees(math.atan(math.sqrt(hx * hx + hz * hz) / (2f * step)));
        }
    }

    /// <summary>
    /// Places trees for one tile: jittered grid (ForestNative.CellSize), density roll from
    /// <see cref="TerrainComposer.ForestDensity"/>, masks (roads/trails/rivers/lots/water, settlements, slope),
    /// species by biome weights, sapling/young/mature size classes and species-specific minimum spacing.
    /// Sequential and seeded per tile → deterministic.
    /// </summary>
    [BurstCompile]
    public struct TreePlacementJob : IJob
    {
        /// <summary>Steepest ground (degrees) trees grow on; cliffs above this stay bare rock.</summary>
        public const float MaxSlopeDeg = 42f;

        [ReadOnly] public WorldGenParams Params;
        [ReadOnly] public LayoutNative Layout;
        [ReadOnly] public ForestNative Forest;
        [ReadOnly] public NativeArray<float> Heights;
        /// <summary>Settlement bounds overlapping the tile (xMin, zMin, xMax, zMax), already inflated.</summary>
        [ReadOnly] public NativeArray<float4> Blocked;
        public int HeightRes;
        public float TileSize, MaxHeight;
        public float2 Origin;
        public uint Seed;
        public int MaxTrees;
        public NativeList<TreeOut> Output;

        public void Execute()
        {
            float cell = Forest.CellSize;
            int cells = (int)math.round(TileSize / cell);
            var placed = new NativeArray<float3>(cells * cells, Allocator.Temp); // x, z (local), z = spacing (0 = empty)
            var rng = new Random(Seed == 0 ? 1u : Seed);
            float cellHa = cell * cell / 10000f;

            for (int cz = 0; cz < cells; cz++)
            {
                for (int cx = 0; cx < cells; cx++)
                {
                    float lx = (cx + rng.NextFloat(0.15f, 0.85f)) * cell, lz = (cz + rng.NextFloat(0.15f, 0.85f)) * cell;
                    float roll = rng.NextFloat(), speciesRoll = rng.NextFloat(), sizeRoll = rng.NextFloat();
                    float scaleRoll = rng.NextFloat(), heightRoll = rng.NextFloat(), rotRoll = rng.NextFloat();
                    if (Output.Length >= MaxTrees) continue;

                    float wx = Origin.x + lx, wz = Origin.y + lz;
                    float h = TileSampling.Height(Heights, HeightRes, TileSize, MaxHeight, lx, lz);
                    var biome = TerrainComposer.Biome(Params, Layout, wx, wz, h);
                    float density = TerrainComposer.ForestDensity(Params, Forest, wx, wz, h, biome);
                    if (roll >= density * cellHa) continue;
                    if (TileSampling.SlopeDeg(Heights, HeightRes, TileSize, MaxHeight, lx, lz) > MaxSlopeDeg) continue;
                    if (IsBlocked(wx, wz)) continue;
                    if (TerrainComposer.Surface(Layout, wx, wz, h).blockTrees) continue;
                    int species = Forest.PickSpecies((int)biome, speciesRoll);
                    if (species < 0) continue;

                    byte size; float s;
                    if (sizeRoll < Forest.SaplingShare) { size = (byte)TreeSizeClass.Sapling; s = math.lerp(0.3f, 0.5f, scaleRoll); }
                    else if (sizeRoll < Forest.SaplingShare + Forest.YoungShare) { size = (byte)TreeSizeClass.Young; s = math.lerp(0.55f, 0.85f, scaleRoll); }
                    else { size = (byte)TreeSizeClass.Mature; s = math.lerp(0.9f, 1.25f, scaleRoll); }
                    float2 sp = Forest.Species[species];
                    float spacing = sp.x * math.max(0.35f, s);
                    bool ok = !TooClose(placed, cells, cx, cz, lx, lz, spacing);
                    for (int attempt = 0; attempt < 4 && !ok; attempt++)
                    {
                        // Re-jitter inside the cell (terrain/biome barely change within 4 m; re-check the hard masks).
                        float nx = (cx + rng.NextFloat(0.05f, 0.95f)) * cell, nz = (cz + rng.NextFloat(0.05f, 0.95f)) * cell;
                        if (TooClose(placed, cells, cx, cz, nx, nz, spacing)) continue;
                        float nh = TileSampling.Height(Heights, HeightRes, TileSize, MaxHeight, nx, nz);
                        if (TerrainComposer.Surface(Layout, Origin.x + nx, Origin.y + nz, nh).blockTrees) continue;
                        lx = nx; lz = nz; h = nh; ok = true;
                    }
                    if (!ok) continue;

                    placed[cz * cells + cx] = new float3(lx, lz, spacing);
                    float scale = s * sp.y;
                    Output.Add(new TreeOut
                    {
                        position = new float3(lx / TileSize, h / MaxHeight, lz / TileSize),
                        species = species, sizeClass = size,
                        widthScale = scale, heightScale = scale * math.lerp(0.9f, 1.15f, heightRoll),
                        rotation = rotRoll * math.PI * 2f
                    });
                }
            }
            placed.Dispose();
        }

        private bool IsBlocked(float x, float z)
        {
            for (int i = 0; i < Blocked.Length; i++)
            {
                var b = Blocked[i];
                if (x >= b.x && z >= b.y && x <= b.z && z <= b.w) return true;
            }
            return false;
        }

        private static bool TooClose(in NativeArray<float3> placed, int cells, int cx, int cz, float lx, float lz, float spacing)
        {
            for (int dz = -2; dz <= 0; dz++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    if (dz == 0 && dx >= 0) break; // only already-visited cells
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= cells) continue;
                    var o = placed[z * cells + x];
                    if (o.z <= 0f) continue;
                    float need = (spacing + o.z) * 0.5f;
                    float ddx = o.x - lx, ddz = o.y - lz;
                    if (ddx * ddx + ddz * ddz < need * need) return true;
                }
            return false;
        }
    }
}
