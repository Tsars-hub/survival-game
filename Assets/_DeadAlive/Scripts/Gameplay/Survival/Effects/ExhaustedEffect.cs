using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    [CreateAssetMenu(menuName = "Dead Alive/Survival/Effects/Exhausted", fileName = "Effect_Exhausted")]
    public class ExhaustedEffect : StatusEffect
    {
        public override bool IsActive(SurvivalContext c) => c.Stats.Get(StatType.Fatigue) >= c.Config.exhaustedThreshold;
        public override void Tick(SurvivalContext c)
        {
            float t = Mathf.InverseLerp(c.Config.exhaustedThreshold, 100f, c.Stats.Get(StatType.Fatigue));
            c.Modifiers.MaxStaminaMul *= Mathf.Lerp(0.7f, 0.45f, t);
            c.Modifiers.StaminaRegenMul *= 0.6f;
            c.Modifiers.MoveSpeedMul *= Mathf.Lerp(1f, 0.85f, t);
        }
    }
}
