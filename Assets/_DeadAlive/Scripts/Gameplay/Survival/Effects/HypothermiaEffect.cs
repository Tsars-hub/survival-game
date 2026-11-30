using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    [CreateAssetMenu(menuName = "Dead Alive/Survival/Effects/Hypothermia", fileName = "Effect_Hypothermia")]
    public class HypothermiaEffect : StatusEffect
    {
        public override bool IsActive(SurvivalContext c) => c.Stats.Get(StatType.BodyTemp) <= c.Config.hypothermiaThreshold;
        public override void Tick(SurvivalContext c)
        {
            c.Stats.ServerModify(StatType.Health, -c.Config.hypothermiaHealthPerHour * c.DeltaGameHours);
            c.Modifiers.StaminaRegenMul *= 0.7f;
            c.Modifiers.MoveSpeedMul *= 0.9f;
            c.Modifiers.NeedsDrainMul *= 1.3f;
            c.LastDamageCause = "Froze to death";
        }
    }
}
