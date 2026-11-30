using System.Collections.Generic;
using DeadAlive.Core;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>Deterministic unique settlement names from <see cref="NameParts"/> (works without an asset).</summary>
    public sealed class NameGenerator
    {
        private readonly NameParts _parts;
        private readonly HashSet<string> _used = new HashSet<string>();
        private DeterministicRandom _rng;

        public NameGenerator(NameParts parts, uint seed)
        {
            _parts = parts;
            _rng = new DeterministicRandom(StableHash.Combine(seed, 0x4E414D45u));
        }

        private NameParts P => _parts;

        public string Next(SettlementType type)
        {
            for (int attempt = 0; attempt < 50; attempt++)
            {
                string name = Make(type);
                if (_used.Add(name)) return name;
            }
            string fallback = Make(type) + " " + (_used.Count + 1);
            _used.Add(fallback);
            return fallback;
        }

        private string Make(SettlementType type)
        {
            string[] pre = P != null ? P.prefixes : new[] { "Pine", "Oak", "Stone" };
            string[] suf = P != null ? P.suffixes : new[] { "ford", "field", "ville" };
            string place = pre[_rng.Range(0, pre.Length)] + suf[_rng.Range(0, suf.Length)];
            switch (type)
            {
                case SettlementType.Farm:
                    string[] sur = P != null ? P.farmSurnames : new[] { "Miller" };
                    string[] kind = { "Farm", "Farm", "Ranch", "Homestead", "Orchard", "Dairy", "Acres" };
                    return sur[_rng.Range(0, sur.Length)] + " " + kind[_rng.Range(0, kind.Length)];
                case SettlementType.Remote:
                    string[] rem = P != null ? P.remoteNames : new[] { "Cabin" };
                    return place + " " + rem[_rng.Range(0, rem.Length)];
                case SettlementType.Industrial:
                    return place + (_rng.Chance(0.5f) ? " Industrial Park" : " Works");
                default:
                    return place;
            }
        }
    }
}
