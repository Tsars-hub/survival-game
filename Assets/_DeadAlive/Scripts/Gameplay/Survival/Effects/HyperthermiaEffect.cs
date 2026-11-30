using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    [CreateAssetMenu(menuName = "Dead Alive/Survival/Effects/Hyperthermia", fileName = "Effect_Hyperthermia")]
    public class HyperthermiaEffect : StatusEffect
    {
        public override bool IsActive(SurvivalContext c) => c.Stats.Get(StatType.BodyTemp) >= c.Config.hyperthermiaThreshold;
        public override void Tick(SurvivalContext c)
        {
            c.Stats.ServerModify(StatType.Thirst, -6f * c.DeltaGameHours);
            c.Modifiers.MaxStaminaMul *= 0.8f;
            c.LastDamageCause = "Died of heatstroke";
        }
    }
}
