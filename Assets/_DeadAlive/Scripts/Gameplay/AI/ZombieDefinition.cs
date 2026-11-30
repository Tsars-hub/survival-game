using UnityEngine;

namespace DeadAlive.Gameplay.AI
{
    [CreateAssetMenu(menuName = "Dead Alive/AI/Zombie Definition", fileName = "Zombie")]
    public class ZombieDefinition : ScriptableObject
    {
        public string id = "shambler";
        public string displayName = "Shambler";
        [Tooltip("Relative spawn weight.")] public float spawnWeight = 1f;

        [Header("Vitals")]
        public float maxHealth = 100f;

        [Header("Movement (m/s)")]
        public float wanderSpeed = 0.8f;
        public float investigateSpeed = 1.2f;
        public float chaseSpeed = 3.0f;
        public float turnSpeed = 240f;

        [Header("Perception")]
        public float sightRange = 32f;
        [Range(10, 360)] public float fieldOfView = 120f;
        [Tooltip("Noise radius multiplier.")] public float hearingMultiplier = 1f;
        public float proximitySense = 2.2f;
        [Tooltip("Seconds without seeing the target before giving up the chase.")]
        public float loseTargetTime = 6f;

        [Header("Attack")]
        public float attackRange = 1.6f;
        public float attackDamage = 12f;
        public float attackCooldown = 1.4f;
        [Range(0, 1)] public float bleedChance = 0.3f;

        [Header("Behaviour")]
        public float wanderRadius = 18f;
        public Vector2 idleTime = new Vector2(2f, 7f);
        public Color placeholderColor = new Color(0.35f, 0.45f, 0.3f);
    }
}
