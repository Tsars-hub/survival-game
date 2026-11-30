using System.Collections.Generic;

namespace DeadAlive.World
{
    /// <summary>Binary min-heap of (key, id). Ties are broken by id so results are deterministic.</summary>
    public sealed class MinHeap
    {
        private readonly List<float> _keys;
        private readonly List<int> _ids;

        public MinHeap(int capacity = 1024) { _keys = new List<float>(capacity); _ids = new List<int>(capacity); }
        public int Count => _keys.Count;
        public void Clear() { _keys.Clear(); _ids.Clear(); }

        private bool Less(int a, int b) => _keys[a] < _keys[b] || (_keys[a] == _keys[b] && _ids[a] < _ids[b]);

        private void Swap(int a, int b)
        {
            (_keys[a], _keys[b]) = (_keys[b], _keys[a]);
            (_ids[a], _ids[b]) = (_ids[b], _ids[a]);
        }

        public void Push(float key, int id)
        {
            _keys.Add(key); _ids.Add(id);
            int i = _keys.Count - 1;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (!Less(i, p)) break;
                Swap(i, p); i = p;
            }
        }

        public int Pop(out float key)
        {
            key = _keys[0];
            int id = _ids[0];
            int last = _keys.Count - 1;
            _keys[0] = _keys[last]; _ids[0] = _ids[last];
            _keys.RemoveAt(last); _ids.RemoveAt(last);
            int i = 0, n = _keys.Count;
            while (true)
            {
                int l = i * 2 + 1, r = l + 1, m = i;
                if (l < n && Less(l, m)) m = l;
                if (r < n && Less(r, m)) m = r;
                if (m == i) break;
                Swap(i, m); i = m;
            }
            return id;
        }
    }
}
