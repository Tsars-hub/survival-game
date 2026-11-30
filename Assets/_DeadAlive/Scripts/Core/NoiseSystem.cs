using System;
using UnityEngine;

namespace DeadAlive.Core
{
    public enum NoiseType { Footstep, Door, Melee, Impact, Voice, Gunshot, Engine, Explosion }

    public readonly struct NoiseEvent
    {
        public readonly Vector3 Position;
        public readonly float Radius;
        public readonly NoiseType Type;
        public readonly GameObject Source;

        public NoiseEvent(Vector3 position, float radius, NoiseType type, GameObject source = null)
        {
            Position = position; Radius = radius; Type = type; Source = source;
        }
    }

    /// <summary>Server-side broadcast of audible events that AI can react to.</summary>
    public static class NoiseSystem
    {
        public static event Action<NoiseEvent> OnNoise;

        public static void Emit(in NoiseEvent e) => OnNoise?.Invoke(e);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => OnNoise = null;
    }
}
