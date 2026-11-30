using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    [CreateAssetMenu(menuName = "Dead Alive/Survival/Effects/Starving", fileName = "Effect_Starving")]
    public class StarvingEffect : StatusEffect
    {
        public override bool IsActive(SurvivalContext c) => c.Stats.Get(StatType.Hunger) <= 0.01f;
        public override void Tick(SurvivalContext c)
        {
            c.Stats.ServerModify(StatType.Health, -c.Config.starvingHealthPerHour * c.DeltaGameHours);
            c.Modifiers.MaxStaminaMul *= 0.7f;
            c.LastDamageCause = "Starved to death";
        }
    }
}
