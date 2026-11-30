namespace DeadAlive.Core
{
    /// <summary>
    /// Implemented by deterministic world objects (doors, loot containers...) that are NOT NetworkObjects.
    /// The world stamper assigns IDs in a deterministic order, so server and clients agree without network traffic.
    /// </summary>
    public interface IStableIdentity
    {
        uint StableId { get; }
        void SetStableId(uint id);
    }

    /// <summary>Anything that can receive damage (players, zombies, animals, destructibles).</summary>
    public interface IDamageable
    {
        bool IsAlive { get; }
        /// <summary>Server only.</summary>
        void ApplyDamage(in DamageInfo info);
    }

    public enum DamageType { Blunt, Sharp, Bite, Bullet, Fall, Starvation, Dehydration, Bleeding, Cold, Heat, Explosion }

    public struct DamageInfo
    {
        public float Amount;
        public DamageType Type;
        public UnityEngine.Vector3 Point;
        public UnityEngine.Vector3 Direction;
        public UnityEngine.GameObject Instigator;
        /// <summary>0-1 chance this hit causes bleeding (players).</summary>
        public float BleedChance;
    }
}
