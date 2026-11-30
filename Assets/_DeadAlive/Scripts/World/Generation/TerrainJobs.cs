using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace DeadAlive.World
{
    [System.Serializable]
    public struct RoadSegment
    {
        public float2 a, b;
        public float width;
    }

    /// <summary>Generates normalized heights for one tile. Output index = z * res + x (TerrainData layout [z,x]).</summary>
    [BurstCompile]
    public struct HeightmapJob : IJobParallelFor
    {
        public WorldGenParams Params;
        [ReadOnly] public LayoutNative Layout;
        public float2 Origin;
        public int Resolution;
        public float TileSize;
        [WriteOnly] public NativeArray<float> Heights;

        public void Execute(int index)
        {
            int x = index % Resolution, z = index / Resolution;
            float step = TileSize / (Resolution - 1);
            float h = TerrainComposer.Height(Params, Layout, Origin.x + x * step, Origin.y + z * step);
            Heights[index] = math.clamp(h / Params.maxHeight, 0f, 1f);
        }
    }

    /// <summary>Computes splat weights for one tile. Output index = (z * res + x) * layers + layer.</summary>
    [BurstCompile]
    public struct SplatmapJob : IJobParallelFor
    {
        public WorldGenParams Params;
        [ReadOnly] public NativeArray<float> Heights;
        [ReadOnly] public LayoutNative Layout;
        public int HeightRes;
        public int AlphaRes;
        public float2 Origin;
        public float TileSize;
        [NativeDisableParallelForRestriction] [WriteOnly] public NativeArray<float> Alpha;

        private float H(int x, int z)
        {
            x = math.clamp(x, 0, HeightRes - 1); z = math.clamp(z, 0, HeightRes - 1);
            return Heights[z * HeightRes + x] * Params.maxHeight;
        }

        public void Execute(int index)
        {
            int ax = index % AlphaRes, az = index / AlphaRes;
            float u = ax / (float)(AlphaRes - 1), v = az / (float)(AlphaRes - 1);
            int hx = (int)math.round(u * (HeightRes - 1)), hz = (int)math.round(v * (HeightRes - 1));
            float cell = TileSize / (HeightRes - 1);
            float h = H(hx, hz);
            float dx = (H(hx + 1, hz) - H(hx - 1, hz)) / (2f * cell);
            float dz = (H(hx, hz + 1) - H(hx, hz - 1)) / (2f * cell);
            float slopeDeg = math.degrees(math.atan(math.sqrt(dx * dx + dz * dz)));
            float wx = Origin.x + u * TileSize, wz = Origin.y + v * TileSize;

            var biome = WorldNoise.Classify(Params, wx, wz, h);
            float grass = 0, dry = 0, forest = 0, rock = 0, sand = 0, mud = 0, snow = 0, asphalt = 0;
            float n = WorldNoise.Fbm(new float2(wx, wz) * 0.02f, 2) * 0.5f + 0.5f;
            switch (biome)
            {
                case BiomeType.Ocean: case BiomeType.Beach: sand = 1; break;
                case BiomeType.Lake: mud = 0.6f; sand = 0.4f; break;
                case BiomeType.Plains: grass = 0.4f + n * 0.3f; dry = 1f - grass; break;
                case BiomeType.Forest: forest = 0.55f + n * 0.3f; grass = 1f - forest; break;
                case BiomeType.Hills: grass = 0.6f; dry = 0.25f; rock = 0.15f; break;
                case BiomeType.Swamp: mud = 0.6f + n * 0.3f; grass = 1f - mud; break;
                case BiomeType.Mountains:
                    float snowT = math.smoothstep(460f, 540f, h);
                    rock = 0.7f * (1f - snowT); grass = 0.3f * (1f - snowT); snow = snowT; break;
            }
            // Steep slopes become rock.
            float rockT = math.smoothstep(28f, 40f, slopeDeg);
            grass *= 1 - rockT; dry *= 1 - rockT; forest *= 1 - rockT; sand *= 1 - rockT; mud *= 1 - rockT; snow *= 1 - rockT * 0.7f;
            rock = rock * (1 - rockT) + rockT;

            var surf = TerrainComposer.Surface(Layout, wx, wz, h);
            // River banks / lake shores: wet mud with sand at the waterline.
            if (surf.bank > 0f)
            {
                float k = 1f - surf.bank;
                grass *= k; dry *= k; forest *= k; snow *= k; rock *= math.lerp(1f, k, 0.5f);
                mud += surf.bank * 0.65f; sand += surf.bank * 0.35f;
            }
            // Fields: ploughed stripes of mud and dry grass.
            if (surf.field > 0f)
            {
                float k = 1f - surf.field;
                grass *= k; forest *= k; rock *= k; sand *= k;
                float stripe = math.frac((wx + wz) * 0.25f) < 0.5f ? 1f : 0f;
                mud += surf.field * (0.4f + 0.4f * stripe); dry += surf.field * (0.6f - 0.4f * stripe);
            }
            // Lots / yards: trampled dry grass and dirt.
            if (surf.lot > 0f)
            {
                float k = 1f - surf.lot * 0.7f;
                forest *= k; rock *= k; snow *= k;
                dry += surf.lot * 0.5f; mud += surf.lot * 0.2f;
            }
            // Dirt tracks (no mesh): mud + dry grass.
            if (surf.dirt > 0f)
            {
                float k = 1f - surf.dirt;
                grass *= k; dry *= k; forest *= k; rock *= k; sand *= k; mud *= k; snow *= k;
                mud += surf.dirt * 0.55f; dry += surf.dirt * 0.45f;
            }
            // Paved roads (also have a ribbon mesh; asphalt splat hides seams under it).
            if (surf.asphalt > 0f)
            {
                float k = 1f - surf.asphalt;
                grass *= k; dry *= k; forest *= k; rock *= k; sand *= k; mud *= k; snow *= k;
                asphalt = math.max(asphalt, surf.asphalt);
            }

            float sum = grass + dry + forest + rock + sand + mud + snow + asphalt;
            if (sum <= 0.0001f) { grass = 1; sum = 1; }
            int b = index * TerrainLayerIndex.Count;
            Alpha[b + TerrainLayerIndex.Grass] = grass / sum;
            Alpha[b + TerrainLayerIndex.DryGrass] = dry / sum;
            Alpha[b + TerrainLayerIndex.ForestFloor] = forest / sum;
            Alpha[b + TerrainLayerIndex.Rock] = rock / sum;
            Alpha[b + TerrainLayerIndex.Sand] = sand / sum;
            Alpha[b + TerrainLayerIndex.Mud] = mud / sum;
            Alpha[b + TerrainLayerIndex.Snow] = snow / sum;
            Alpha[b + TerrainLayerIndex.Asphalt] = asphalt / sum;
        }

        public static float DistanceToSegment(float2 p, float2 a, float2 b)
        {
            float2 ab = b - a;
            float t = math.saturate(math.dot(p - a, ab) / math.max(math.lengthsq(ab), 1e-4f));
            return math.distance(p, a + ab * t);
        }
    }
}
