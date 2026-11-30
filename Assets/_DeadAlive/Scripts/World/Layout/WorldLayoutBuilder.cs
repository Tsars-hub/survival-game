using System;
using System.Collections.Generic;
using DeadAlive.Core;
using Unity.Mathematics;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>All ScriptableObject inputs of the layout pipeline (read-only during generation).</summary>
    [Serializable]
    public class LayoutInputs
    {
        public WorldGenSettings world;
        public HydrologySettings hydrology;
        public RoadSettings roads;
        public BuildingCatalog catalog;
        public SettlementDensityProfile density;
        public NameParts names;
        public BuildingArchetype[] archetypes;

        public bool IsValid => world != null && hydrology != null && roads != null && density != null;

        /// <summary>Main thread only (uses JsonUtility). Changes when any generation-relevant setting changes.</summary>
        public ulong ComputeSettingsHash()
        {
            string s = JsonUtility.ToJson(world) + JsonUtility.ToJson(hydrology) + JsonUtility.ToJson(roads) + JsonUtility.ToJson(density)
                       + (names != null ? JsonUtility.ToJson(names) : "");
            if (archetypes != null) foreach (var a in archetypes) if (a != null) s += a.id + a.widthRange + a.depthRange + a.floors + a.zones + a.spawnWeight;
            if (catalog != null && catalog.buildings != null) foreach (var b in catalog.buildings) if (b != null) s += b.id + b.footprint + b.zones + b.weight;
            var bytes = System.Text.Encoding.UTF8.GetBytes(s);
            return LayoutHash.Fnv1a64(bytes);
        }
    }

    /// <summary>Progress report of the layout pipeline (stage name + 0..1).</summary>
    public delegate void LayoutProgress(string stage, float progress01);

    /// <summary>
    /// Deterministic world layout pipeline. <see cref="Prepare"/> runs on the main thread (Burst grid job);
    /// <see cref="Run"/> is pure C# and may run on a worker thread.
    /// </summary>
    public sealed class WorldLayoutBuilder
    {
        public readonly int Seed, WorldSize;
        public readonly WorldGenParams Params;
        public readonly LayoutInputs Inputs;
        public LayoutGrid Grid { get; private set; }
        public HydrologyResult Hydrology { get; private set; }
        public readonly Dictionary<string, double> StageMs = new Dictionary<string, double>();
        private ulong _settingsHash;

        public WorldLayoutBuilder(int seed, int worldSize, LayoutInputs inputs)
        {
            Seed = seed; WorldSize = worldSize; Inputs = inputs;
            Params = inputs.world.BuildParams(seed, worldSize);
        }

        /// <summary>Main thread: base height grid + settings hash.</summary>
        public void Prepare()
        {
            var t = DateTime.UtcNow;
            Grid = LayoutGrid.Build(Params, WorldSize, Inputs.hydrology.cellSize);
            _settingsHash = Inputs.ComputeSettingsHash();
            StageMs["Grid"] = (DateTime.UtcNow - t).TotalMilliseconds;
        }

        /// <summary>Any thread: runs all stages and returns the finished layout (contentHash filled by serializing).</summary>
        public WorldLayout Run(LayoutProgress progress = null)
        {
            if (Grid == null) throw new InvalidOperationException("Call Prepare() on the main thread first.");
            var layout = new WorldLayout { seed = Seed, worldSize = WorldSize, settingsHash = _settingsHash };

            Stage("Hydrology", 0.1f, progress, () =>
            {
                Hydrology = HydrologySolver.Solve(Grid, Inputs.hydrology);
                layout.rivers.AddRange(Hydrology.Rivers);
                layout.lakes.AddRange(Hydrology.Lakes);
            });

            List<SettlementData> sites = null;
            Stage("Sites", 0.25f, progress, () =>
            {
                var selector = new SiteSelector(Grid, Hydrology, Inputs.density, Params, (uint)Seed);
                sites = selector.Run(new NameGenerator(Inputs.names, (uint)Seed));
                Warnings.AddRange(selector.Warnings);
            });

            Stage("Roads", 0.45f, progress, () =>
            {
                var roads = new RoadNetworkBuilder(Grid, Hydrology, Inputs.roads, Inputs.density, layout);
                roads.Build(sites);
                Warnings.AddRange(roads.Warnings);
            });

            Stage("SettlementLayout", 0.75f, progress, () =>
            {
                var picker = new BuildingPicker(Inputs.catalog, Inputs.archetypes);
                var layouter = new SettlementLayouter(Grid, Hydrology, layout, Inputs.density, Inputs.roads, picker, (uint)Seed);
                layouter.Run(sites);
                Warnings.AddRange(layouter.Warnings);
                layout.settlements.AddRange(sites);
            });

            Stage("Trails", 0.9f, progress, () =>
            {
                var trails = new TrailBuilder(Grid, Hydrology, Inputs.roads, layout);
                trails.Build((uint)Seed);
                Warnings.AddRange(trails.Warnings);
            });

            progress?.Invoke("Done", 1f);
            return layout;
        }

        public readonly List<string> Warnings = new List<string>();

        /// <summary>Convenience for editor/tests/host: Prepare + Run on the calling (main) thread.</summary>
        public static WorldLayout BuildBlocking(int seed, int worldSize, LayoutInputs inputs, out WorldLayoutBuilder builder)
        {
            builder = new WorldLayoutBuilder(seed, worldSize, inputs);
            builder.Prepare();
            var layout = builder.Run();
            LayoutSerializer.Serialize(layout); // fills contentHash
            return layout;
        }

        private void Stage(string name, float p, LayoutProgress progress, Action a)
        {
            progress?.Invoke(name, p);
            var t = DateTime.UtcNow;
            a();
            StageMs[name] = (DateTime.UtcNow - t).TotalMilliseconds;
        }

        }
    }
