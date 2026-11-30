using System;
using UnityEngine;

namespace DeadAlive.Core
{
    /// <summary>Global C# event hub for decoupled, local (non-networked) notifications.</summary>
    public static class GameEvents
    {
        /// <summary>Raised on the owning client when its local player object is spawned/despawned.</summary>
        public static event Action<GameObject> LocalPlayerSpawned;
        public static event Action LocalPlayerDespawned;
        /// <summary>Raised on the owning client when the local player died. Arg: cause.</summary>
        public static event Action<string> LocalPlayerDied;
        /// <summary>Raised when the world (terrain around spawn) is ready for gameplay.</summary>
        public static event Action WorldReady;
        /// <summary>Raised when UI wants exclusive cursor (inventory, pause...). Arg: open count changed.</summary>
        public static event Action<bool> UiFocusChanged;
        /// <summary>World layout progress for loading UI. Args: stage text, progress 0..1, isDownload.</summary>
        public static event Action<string, float, bool> LayoutProgress;

        public static void RaiseLayoutProgress(string stage, float progress01, bool download) => LayoutProgress?.Invoke(stage, progress01, download);

        public static void RaiseLocalPlayerSpawned(GameObject p) => LocalPlayerSpawned?.Invoke(p);
        public static void RaiseLocalPlayerDespawned() => LocalPlayerDespawned?.Invoke();
        public static void RaiseLocalPlayerDied(string cause) => LocalPlayerDied?.Invoke(cause);
        public static void RaiseWorldReady() => WorldReady?.Invoke();
        public static void RaiseUiFocusChanged(bool uiHasFocus) => UiFocusChanged?.Invoke(uiHasFocus);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            LocalPlayerSpawned = null; LocalPlayerDespawned = null; LocalPlayerDied = null; WorldReady = null; UiFocusChanged = null; LayoutProgress = null;
        }
    }

    /// <summary>Tracks how many UI panels request the cursor; gameplay input is blocked while > 0.</summary>
    public static class UiFocus
    {
        private static int _count;
        public static bool HasFocus => _count > 0;

        public static void Push() { _count++; Apply(); }
        public static void Pop() { _count = Mathf.Max(0, _count - 1); Apply(); }
        public static void Reset() { _count = 0; Apply(); }

        private static void Apply()
        {
            Cursor.lockState = HasFocus ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = HasFocus;
            GameEvents.RaiseUiFocusChanged(HasFocus);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _count = 0;
    }
}
