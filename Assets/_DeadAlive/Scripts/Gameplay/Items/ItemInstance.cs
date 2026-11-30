using System;
using Unity.Netcode;

namespace DeadAlive.Gameplay.Items
{
    /// <summary>
    /// A concrete item. <c>uid</c> is unique per world; items that provide storage own the container with id == uid.
    /// </summary>
    [Serializable]
    public struct ItemInstance : INetworkSerializable, IEquatable<ItemInstance>
    {
        public uint uid;
        public ushort defIndex;
        public ushort count;
        public float condition;
        public float charge;

        public bool IsEmpty => uid == 0;
        public ItemDefinition Def => ItemDatabase.Active != null ? ItemDatabase.Active.Get(defIndex) : null;

        public static ItemInstance Empty => default;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref uid);
            s.SerializeValue(ref defIndex);
            s.SerializeValue(ref count);
            s.SerializeValue(ref condition);
            s.SerializeValue(ref charge);
        }

        public bool Equals(ItemInstance o) => uid == o.uid && defIndex == o.defIndex && count == o.count && condition.Equals(o.condition) && charge.Equals(o.charge);
        public override bool Equals(object obj) => obj is ItemInstance o && Equals(o);
        public override int GetHashCode() => (int)uid ^ (defIndex << 16) ^ count;
    }

    /// <summary>Save-friendly item representation (string IDs). Nesting is expressed via <see cref="parent"/> (flat, no recursion).</summary>
    [Serializable]
    public class ItemSaveData
    {
        public string id;
        public uint uid;
        public int count;
        public float condition;
        public float charge;
        public int x, y;
        public bool rotated;
        [UnityEngine.Tooltip("Index of the containing itemwithin the same ContainerSaveData.items list (-1 = the container itself).")]
        public int parent = -1;
    }

    /// <summary>A container and everything inside it (including items inside nested backpacks), flattened.</summary>
    [Serializable]
    public class ContainerSaveData
    {
        public int w, h;
        public System.Collections.Generic.List<ItemSaveData> items = new System.Collections.Generic.List<ItemSaveData>();
    }
}
