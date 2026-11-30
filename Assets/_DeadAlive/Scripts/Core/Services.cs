using System;
using System.Collections.Generic;

namespace DeadAlive.Core
{
    /// <summary>Minimal service registry for cross-system singletons (world, save, time...).</summary>
    public static class Services
    {
        private static readonly Dictionary<Type, object> _services = new Dictionary<Type, object>();

        public static void Register<T>(T service) where T : class => _services[typeof(T)] = service;

        public static void Unregister<T>(T service) where T : class
        {
            if (_services.TryGetValue(typeof(T), out var s) && ReferenceEquals(s, service))
                _services.Remove(typeof(T));
        }

        public static T Get<T>() where T : class => _services.TryGetValue(typeof(T), out var s) ? (T)s : null;

        public static bool TryGet<T>(out T service) where T : class
        {
            service = Get<T>();
            return service != null;
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _services.Clear();
    }
}
