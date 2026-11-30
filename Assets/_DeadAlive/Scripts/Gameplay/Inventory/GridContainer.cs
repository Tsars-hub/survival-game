using System;
using System.Collections.Generic;
using DeadAlive.Gameplay.Items;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Inventory
{
    [Serializable]
    public struct GridEntry : INetworkSerializable
    {
        public ItemInstance item;
        public byte x, y;
        public bool rotated;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            item.NetworkSerialize(s);
            s.SerializeValue(ref x);
            s.SerializeValue(ref y);
            s.SerializeValue(ref rotated);
        }
    }

    /// <summary>
    /// Tetris-style inventory grid. Pure C# (no Unity objects) so it is unit-testable and server-friendly.
    /// Item sizes come from a size resolver so tests can run without an ItemDatabase.
    /// </summary>
    public class GridContainer
    {
        public uint Id { get; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public string Label { get; set; }
        /// <summary>Incremented on every change (used to detect dirty containers for network sync).</summary>
        public int Version { get; private set; }

        private readonly List<GridEntry> _entries = new List<GridEntry>();
        private readonly Func<ItemInstance, Vector2Int> _sizeOf;
        private readonly Func<ItemInstance, int> _maxStackOf;

        public IReadOnlyList<GridEntry> Entries => _entries;
        public bool IsEmpty => _entries.Count == 0;

        public GridContainer(uint id, int width, int height, string label = null,
            Func<ItemInstance, Vector2Int> sizeOf = null, Func<ItemInstance, int> maxStackOf = null)
        {
            Id = id;
            Width = width;
            Height = height;
            Label = label;
            _sizeOf = sizeOf ?? DefaultSize;
            _maxStackOf = maxStackOf ?? DefaultMaxStack;
        }

        private static Vector2Int DefaultSize(ItemInstance i) { var d = i.Def; return d != null ? d.size : Vector2Int.one; }
        private static int DefaultMaxStack(ItemInstance i) { var d = i.Def; return d != null ? d.maxStack : 1; }

        public Vector2Int SizeOf(ItemInstance item, bool rotated)
        {
            var s = _sizeOf(item);
            return rotated ? new Vector2Int(s.y, s.x) : s;
        }

        public void MarkDirty() => Version++;

        public bool CanPlace(ItemInstance item, int x, int y, bool rotated, uint ignoreUid = 0)
        {
            var s = SizeOf(item, rotated);
            if (x < 0 || y < 0 || x + s.x > Width || y + s.y > Height) return false;
            foreach (var e in _entries)
            {
                if (e.item.uid == ignoreUid) continue;
                var es = SizeOf(e.item, e.rotated);
                if (x < e.x + es.x && x + s.x > e.x && y < e.y + es.y && y + s.y > e.y) return false;
            }
            return true;
        }

        public bool TryPlace(ItemInstance item, int x, int y, bool rotated)
        {
            if (item.IsEmpty || Contains(item.uid) || !CanPlace(item, x, y, rotated)) return false;
            _entries.Add(new GridEntry { item = item, x = (byte)x, y = (byte)y, rotated = rotated });
            Version++;
            return true;
        }

        /// <summary>Finds a free spot (tries both orientations).</summary>
        public bool TryFindSpot(ItemInstance item, out int x, out int y, out bool rotated)
        {
            for (int r = 0; r < 2; r++)
            {
                rotated = r == 1;
                var s = SizeOf(item, rotated);
                if (rotated && s.x == s.y) break;
                for (y = 0; y <= Height - s.y; y++)
                    for (x = 0; x <= Width - s.x; x++)
                        if (CanPlace(item, x, y, rotated)) return true;
            }
            x = y = 0; rotated = false;
            return false;
        }

        /// <summary>Merges into existing stacks first, then places the remainder. Returns the amount that did NOT fit.</summary>
        public int TryAutoPlace(ref ItemInstance item, Func<uint> allocateUid = null)
        {
            int remaining = item.count;
            int maxStack = _maxStackOf(item);
            if (maxStack > 1)
            {
                for (int i = 0; i < _entries.Count && remaining > 0; i++)
                {
                    var e = _entries[i];
                    if (e.item.defIndex != item.defIndex || e.item.uid == item.uid || e.item.count >= maxStack) continue;
                    int add = Mathf.Min(maxStack - e.item.count, remaining);
                    e.item.count = (ushort)(e.item.count + add);
                    _entries[i] = e;
                    remaining -= add;
                    Version++;
                }
            }
            if (remaining <= 0) { item.count = 0; return 0; }
            item.count = (ushort)remaining;
            if (TryFindSpot(item, out int x, out int y, out bool rot) && TryPlace(item, x, y, rot)) return 0;
            return remaining;
        }

        public bool Contains(uint uid) => IndexOf(uid) >= 0;

        public int IndexOf(uint uid)
        {
            for (int i = 0; i < _entries.Count; i++) if (_entries[i].item.uid == uid) return i;
            return -1;
        }

        public bool TryGet(uint uid, out GridEntry entry)
        {
            int i = IndexOf(uid);
            entry = i >= 0 ? _entries[i] : default;
            return i >= 0;
        }

        public bool Remove(uint uid, out GridEntry removed)
        {
            int i = IndexOf(uid);
            removed = i >= 0 ? _entries[i] : default;
            if (i < 0) return false;
            _entries.RemoveAt(i);
            Version++;
            return true;
        }

        /// <summary>Replace the item data of an existing entry (count, condition, charge).</summary>
        public bool Update(ItemInstance item)
        {
            int i = IndexOf(item.uid);
            if (i < 0) return false;
            var e = _entries[i];
            if (item.count == 0) { _entries.RemoveAt(i); Version++; return true; }
            e.item = item;
            _entries[i] = e;
            Version++;
            return true;
        }

        public bool Move(uint uid, int x, int y, bool rotated)
        {
            int i = IndexOf(uid);
            if (i < 0) return false;
            var e = _entries[i];
            if (!CanPlace(e.item, x, y, rotated, uid)) return false;
            e.x = (byte)x; e.y = (byte)y; e.rotated = rotated;
            _entries[i] = e;
            Version++;
            return true;
        }

        public int CountOf(int defIndex)
        {
            int c = 0;
            foreach (var e in _entries) if (e.item.defIndex == defIndex) c += e.item.count;
            return c;
        }

        public void Clear()
        {
            _entries.Clear();
            Version++;
        }

        public float ShallowWeight(Func<ItemInstance, float> weightOf)
        {
            float w = 0f;
            foreach (var e in _entries) w += weightOf(e.item);
            return w;
        }

        public ContainerSnapshot ToSnapshot() => new ContainerSnapshot
        {
            id = Id, width = (byte)Width, height = (byte)Height, label = Label ?? string.Empty, entries = _entries.ToArray()
        };
    }

    /// <summary>Network copy of a container for clients that are allowed to view it.</summary>
    public struct ContainerSnapshot : INetworkSerializable
    {
        public uint id;
        public byte width, height;
        public string label;
        public GridEntry[] entries;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref id);
            s.SerializeValue(ref width);
            s.SerializeValue(ref height);
            if (s.IsReader) label = string.Empty;
            s.SerializeValue(ref label);
            int n = entries?.Length ?? 0;
            s.SerializeValue(ref n);
            if (s.IsReader) entries = new GridEntry[n];
            for (int i = 0; i < n; i++) entries[i].NetworkSerialize(s);
        }
    }
}
