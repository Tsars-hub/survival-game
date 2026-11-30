using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    [CreateAssetMenu(menuName = "Dead Alive/Survival/Effects/Blood Loss", fileName = "Effect_BloodLoss")]
    public class BloodLossEffect : StatusEffect
    {
        public override bool IsActive(SurvivalContext c) => c.Stats.Get(StatType.BloodVolume) < c.Config.bloodLossThreshold;
        public override void Tick(SurvivalContext c)
        {
            float blood = c.Stats.Get(StatType.BloodVolume);
            float t = Mathf.InverseLerp(c.Config.bloodLossThreshold, c.Config.criticalBloodThreshold, blood);
            c.Modifiers.MoveSpeedMul *= Mathf.Lerp(1f, 0.7f, t);
            c.Modifiers.MaxStaminaMul *= Mathf.Lerp(1f, 0.5f, t);
            if (blood <= c.Config.criticalBloodThreshold)
            {
                c.Stats.ServerModify(StatType.Health, -c.Config.criticalBloodHealthPerSecond * c.DeltaSeconds);
                c.LastDamageCause = "Bled out";
            }
        }
    }
}
