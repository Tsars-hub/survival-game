using UnityEngine;

namespace DeadAlive.Gameplay.Survival
{
    /// <summary>Accumulates movement/stamina modifiers from all active effects this tick.</summary>
    public struct SurvivalModifiers
    {
        public float MoveSpeedMul;
        public float StaminaRegenMul;
        public float MaxStaminaMul;
        public float StaminaDrainMul;
        public float NeedsDrainMul;

        public static SurvivalModifiers Default => new SurvivalModifiers
        {
            MoveSpeedMul = 1f, StaminaRegenMul = 1f, MaxStaminaMul = 1f, StaminaDrainMul = 1f, NeedsDrainMul = 1f
        };
    }

    /// <summary>Per-tick data handed to effects.</summary>
    public class SurvivalContext
    {
        public SurvivalStats Stats;
        public SurvivalConfig Config;
        public float DeltaSeconds;
        public float DeltaGameHours;
        public float AmbientTemperature;
        public float CarryWeightKg;
        public float CarryCapacityKg;
        public int Wounds;
        public bool IsSleeping;
        public StatusFlags Flags;
        public SurvivalModifiers Modifiers;
        public string LastDamageCause;
    }

    /// <summary>Data-driven survival condition. Evaluated on the server each survival tick.</summary>
    public abstract class StatusEffect : ScriptableObject
    {
        [Tooltip("Flag raised (for HUD icons) while active.")]
        public StatusFlags flag;
        public string displayName;
        [TextArea] public string description;

        public abstract bool IsActive(SurvivalContext ctx);
        public abstract void Tick(SurvivalContext ctx);
    }
}
