using System.Collections.Generic;
using UnityEngine;

namespace DeadAlive.Core
{
    /// <summary>A server-side system that persists state as a JSON string under a stable key.</summary>
    public interface ISaveable
    {
        string SaveId { get; }
        string CaptureState();
        void RestoreState(string json);
    }

    /// <summary>Registry of world-level saveables. SaveManager iterates it on save/load.</summary>
    public static class SaveRegistry
    {
        private static readonly List<ISaveable> _saveables = new List<ISaveable>();
        public static IReadOnlyList<ISaveable> All => _saveables;

        /// <summary>Raised when a saveable registers after the world was loaded so it can be restored late.</summary>
        public static event System.Action<ISaveable> OnRegistered;

        public static void Register(ISaveable s)
        {
            if (!_saveables.Contains(s)) _saveables.Add(s);
            OnRegistered?.Invoke(s);
        }

        public static void Unregister(ISaveable s) => _saveables.Remove(s);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _saveables.Clear(); OnRegistered = null; }
    }
}
