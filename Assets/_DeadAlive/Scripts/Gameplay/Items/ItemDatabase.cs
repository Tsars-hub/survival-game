using System.Collections.Generic;
using UnityEngine;

namespace DeadAlive.Gameplay.Items
{
    /// <summary>
    /// All item definitions. Network messages reference items by index (identical across peers of the same build);
    /// saves reference them by stable string ID.
    /// </summary>
    [CreateAssetMenu(menuName = "Dead Alive/Items/Item Database", fileName = "ItemDatabase")]
    public class ItemDatabase : ScriptableObject
    {
        [SerializeField] private List<ItemDefinition> _items = new List<ItemDefinition>();

        private Dictionary<string, int> _byId;

        public static ItemDatabase Active { get; private set; }
        public IReadOnlyList<ItemDefinition> Items => _items;

        private void OnEnable()
        {
            Active = this;
            _byId = null;
        }

        public void MakeActive() { Active = this; _byId = null; }

        private void BuildIndex()
        {
            _byId = new Dictionary<string, int>();
            for (int i = 0; i < _items.Count; i++)
                if (_items[i] != null && !string.IsNullOrEmpty(_items[i].id)) _byId[_items[i].id] = i;
        }

        public ItemDefinition Get(int index) => index >= 0 && index < _items.Count ? _items[index] : null;

        public ItemDefinition Get(string id)
        {
            int i = IndexOf(id);
            return i >= 0 ? _items[i] : null;
        }

        public int IndexOf(string id)
        {
            if (_byId == null) BuildIndex();
            return id != null && _byId.TryGetValue(id, out var i) ? i : -1;
        }

        public int IndexOf(ItemDefinition def) => def != null ? IndexOf(def.id) : -1;

#if UNITY_EDITOR
        public void EditorSetItems(List<ItemDefinition> items)
        {
            _items = items;
            _byId = null;
        }
#endif
    }
}
