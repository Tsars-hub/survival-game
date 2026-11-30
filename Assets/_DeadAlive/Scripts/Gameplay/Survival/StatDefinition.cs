using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    [CreateAssetMenu(menuName = "Dead Alive/Survival/Stat Definition", fileName = "Stat")]
    public class StatDefinition : ScriptableObject
    {
        public StatType type;
        public string displayName;
        public float min = 0f;
        public float max = 100f;
        public float start = 100f;
        [Tooltip("Passive change per in-game hour (negative = drain). Real-time stats (stamina) use per-second rates in SurvivalConfig.")]
        public float baseRatePerGameHour = 0f;
    }
}
