using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    [CreateAssetMenu(menuName = "Dead Alive/Survival/Effects/Bleeding", fileName = "Effect_Bleeding")]
    public class BleedingEffect : StatusEffect
    {
        public override bool IsActive(SurvivalContext c) => c.Wounds > 0;
        public override void Tick(SurvivalContext c)
        {
            c.Stats.ServerModify(StatType.BloodVolume, -c.Config.bleedPerWoundPerSecond * c.Wounds * c.DeltaSeconds);
            c.LastDamageCause = "Bled out";
        }
    }
}
