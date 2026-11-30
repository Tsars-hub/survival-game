using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    [CreateAssetMenu(menuName = "Dead Alive/Survival/Effects/Overweight", fileName = "Effect_Overweight")]
    public class OverweightEffect : StatusEffect
    {
        public override bool IsActive(SurvivalContext c) => c.CarryWeightKg > c.CarryCapacityKg;
        public override void Tick(SurvivalContext c)
        {
            float ratio = c.CarryWeightKg / Mathf.Max(1f, c.CarryCapacityKg);
            c.Modifiers.MoveSpeedMul *= Mathf.Max(c.Config.minOverweightSpeedMul, 1f - (ratio - 1f) * 0.6f);
            c.Modifiers.StaminaDrainMul *= 1f + (ratio - 1f) * 1.5f;
            c.Modifiers.StaminaRegenMul *= Mathf.Max(0.3f, 1f - (ratio - 1f));
            if (ratio >= c.Config.noSprintRatio) c.Flags |= StatusFlags.NoSprint;
        }
    }
}
