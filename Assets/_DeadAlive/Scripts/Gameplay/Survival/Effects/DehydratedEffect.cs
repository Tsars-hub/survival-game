using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    [CreateAssetMenu(menuName = "Dead Alive/Survival/Effects/Dehydrated", fileName = "Effect_Dehydrated")]
    public class DehydratedEffect : StatusEffect
    {
        public override bool IsActive(SurvivalContext c) => c.Stats.Get(StatType.Thirst) <= 0.01f;
        public override void Tick(SurvivalContext c)
        {
            c.Stats.ServerModify(StatType.Health, -c.Config.dehydratedHealthPerHour * c.DeltaGameHours);
            c.Modifiers.StaminaRegenMul *= 0.6f;
            c.LastDamageCause = "Died of dehydration";
        }
    }
}
