using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    public enum StatType { Health = 0, Stamina = 1, Hunger = 2, Thirst = 3, BodyTemp = 4, Fatigue = 5, BloodVolume = 6 }

    [System.Flags]
    public enum StatusFlags
    {
        None = 0,
        Bleeding = 1 << 0,
        Starving = 1 << 1,
        Dehydrated = 1 << 2,
        Exhausted = 1 << 3,
        Hypothermia = 1 << 4,
        Hyperthermia = 1 << 5,
        Overweight = 1 << 6,
        BloodLoss = 1 << 7,
        Sleeping = 1 << 8,
        Hungry = 1 << 9,
        Thirsty = 1 << 10,
        Cold = 1 << 11,
        Tired = 1 << 12,
        NoSprint = 1 << 13
    }

/// <summary>All survival tuning in one asset. Effects read their thresholds from here.</summary>
    [CreateAssetMenu(menuName = "Dead Alive/Survival/Survival Config", fileName = "SurvivalConfig")]
    public class SurvivalConfig : ScriptableObject
    {
        [Header("Stats")]
        public StatDefinition[] stats;
        [Tooltip("Status effects evaluated every survival tick (order matters).")]
        public StatusEffect[] effects;

        [Header("Stamina (real-time)")]
        public float sprintDrainPerSecond = 12f;
        public float staminaRegenPerSecond = 9f;
        public float staminaRegenDelay = 1.2f;
        public float jumpStaminaCost = 10f;

        [Header("Activity multipliers (hunger/thirst/fatigue)")]
        public float sprintActivityMultiplier = 2.2f;
        public float moveActivityMultiplier = 1.25f;

        [Header("Fatigue")]
        public float tiredThreshold = 60f;
        public float exhaustedThreshold = 85f;
        public float sleepFatigueRecoveryPerSecond = 1.5f;
        [Tooltip("Hunger/thirst drain multiplier while sleeping (real-time based).")] public float sleepNeedsMultiplier = 3f;

        [Header("Hunger / Thirst")]
        public float hungryThreshold = 30f;
        public float thirstyThreshold = 30f;
        public float starvingHealthPerHour = 5f;
        public float dehydratedHealthPerHour = 9f;

        [Header("Temperature")]
        public float normalBodyTemp = 37f;
        public float comfortAmbient = 18f;
        [Tooltip("°C body change per °C ambient deviation (before insulation).")] public float ambientInfluence = 0.09f;
        public float bodyTempChangePerHour = 1.2f;
        public float coldThreshold = 36f;
        public float hypothermiaThreshold = 35f;
        public float hyperthermiaThreshold = 39f;
        public float hypothermiaHealthPerHour = 6f;

        [Header("Blood & Health")]
        public float bleedPerWoundPerSecond = 0.22f;
        public float bloodRegenPerHour = 3f;
        public float bloodLossThreshold = 60f;
        public float criticalBloodThreshold = 30f;
        public float criticalBloodHealthPerSecond = 0.6f;
        public float healthRegenPerHour = 2f;
        public int maxWounds = 5;

        [Header("Weight")]
        public float baseCarryCapacityKg = 25f;
        [Tooltip("Above capacity * this value sprinting is disabled.")] public float noSprintRatio = 1.5f;
        public float minOverweightSpeedMul = 0.4f;

        public StatDefinition Get(StatType t)
        {
            if (stats != null) foreach (var s in stats) if (s != null && s.type == t) return s;
            return null;
        }
    }
}
