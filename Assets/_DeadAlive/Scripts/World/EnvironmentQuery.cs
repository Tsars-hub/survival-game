using DeadAlive.Core;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Facade for environment state used by gameplay (temperature, game-time scale).
    /// TimeOfDayManager registers providers; sensible fallbacks keep gameplay working without it.
    /// </summary>
    public static class EnvironmentQuery
    {
        public interface IProvider
        {
            float AmbientTemperatureAt(Vector3 position);
            /// <summary>In-game hours that pass per real second.</summary>
            float GameHoursPerSecond { get; }
            double WorldTimeHours { get; }
            /// <summary>0 at midnight, 1 at noon (sun strength).</summary>
            float Daylight { get; }
        }

        private static IProvider _provider;

        public static void SetProvider(IProvider p) => _provider = p;
        public static void ClearProvider(IProvider p) { if (_provider == p) _provider = null; }

        public static float GameHoursPerSecond =>
            _provider?.GameHoursPerSecond ?? 24f / Mathf.Max(1f, GameSession.Settings.dayLengthMinutes * 60f);

        public static double WorldTimeHours => _provider?.WorldTimeHours ?? GameSession.Settings.startHour;
        public static float Daylight => _provider?.Daylight ?? 1f;

        public static float AmbientTemperatureAt(Vector3 p)
        {
            if (_provider != null) return _provider.AmbientTemperatureAt(p);
            var gen = Services.Get<WorldGenerator>();
            return gen != null && gen.IsInitialized ? gen.BaseTemperatureAt(p) : 16f;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _provider = null;
    }
}
