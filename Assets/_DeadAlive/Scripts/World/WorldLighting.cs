using DeadAlive.Core;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>Scene-owned references to the sun/moon lights, exposed via Services for runtime-spawned systems.</summary>
    public class WorldLighting : MonoBehaviour
    {
        [Header("Lights")]
        [SerializeField] private Light _sun;
        [SerializeField] private Light _moon;

        public Light Sun => _sun;
        public Light Moon => _moon;

        private void Awake() => Services.Register(this);
        private void OnDestroy() => Services.Unregister(this);
    }
}
