using System;
using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.Items;
using UnityEngine;

namespace DeadAlive.Gameplay.Loot
{
    [Serializable]
    public struct LootEntry
    {
        [Tooltip("Item to spawn (leave empty when using a sub-table).")]
        public ItemDefinition item;
        [Tooltip("Optional nested table rolled instead of an item.")]
        public LootTable subTable;
        [Min(0f)] public float weight;
        public Vector2Int count;
        [Tooltip("Condition range (0-1).")]
        public Vector2 condition;
        [Tooltip("Charge range (0-1) for powered items.")]
        public Vector2 charge;
    }

    public struct LootRoll
    {
        public ItemDefinition item;
        public int count;
        public float condition;
        public float charge;
    }

    [CreateAssetMenu(menuName = "Dead Alive/Loot/Loot Table", fileName = "LootTable")]
    public class LootTable : ScriptableObject
    {
        [Tooltip("Number of rolls (inclusive range).")]
        public Vector2Int rolls = new Vector2Int(1, 3);
        [Tooltip("Chance the whole container is empty (already looted before the player).")]
        [Range(0, 1)] public float emptyChance = 0.2f;
        public LootEntry[] entries;

        /// <summary>Weight multiplier per rarity for a given settlement loot tier and server multiplier.</summary>
        public static float RarityMultiplier(Rarity r, int tier) => r switch
        {
            Rarity.Common => 1f,
            Rarity.Uncommon => 1f + 0.15f * tier,
            Rarity.Rare => 0.8f + 0.35f * tier,
            Rarity.VeryRare => 0.5f + 0.5f * tier,
            Rarity.Legendary => 0.25f + 0.6f * tier,
            _ => 1f
        };

        public void Roll(ref DeterministicRandom rng, int tier, float lootMultiplier, List<LootRoll> output, int depth = 0)
        {
            if (entries == null || entries.Length == 0 || depth > 4) return;
            if (depth == 0 && rng.Chance(Mathf.Clamp01(emptyChance / Mathf.Max(0.1f, lootMultiplier)))) return;
            int n = rng.Range(rolls.x, rolls.y + 1);
            if (depth == 0) n = Mathf.Max(0, Mathf.RoundToInt(n * lootMultiplier));
            for (int i = 0; i < n; i++)
            {
                var e = Pick(ref rng, tier);
                if (e.subTable != null) { e.subTable.Roll(ref rng, tier, 1f, output, depth + 1); continue; }
                if (e.item == null) continue;
                int count = Mathf.Max(1, rng.Range(Mathf.Max(1, e.count.x), Mathf.Max(1, e.count.y) + 1));
                Vector2 cond = e.condition == Vector2.zero ? new Vector2(0.3f, 1f) : e.condition;
                Vector2 chg = e.charge == Vector2.zero ? new Vector2(0.1f, 0.9f) : e.charge;
                output.Add(new LootRoll
                {
                    item = e.item,
                    count = Mathf.Min(count, Mathf.Max(1, e.item.maxStack)),
                    condition = rng.Range(cond.x, cond.y),
                    charge = rng.Range(chg.x, chg.y)
                });
            }
        }

        private LootEntry Pick(ref DeterministicRandom rng, int tier)
        {
            float total = 0f;
            foreach (var e in entries) total += EffectiveWeight(e, tier);
            float r = rng.NextFloat() * total;
            foreach (var e in entries)
            {
                r -= EffectiveWeight(e, tier);
                if (r <= 0f) return e;
            }
            return entries[entries.Length - 1];
        }

        public static float EffectiveWeight(LootEntry e, int tier) => e.weight * (e.item != null ? RarityMultiplier(e.item.rarity, tier) : 1f);
    }
}
