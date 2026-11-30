using System;
using System.Collections.Generic;
using DeadAlive.Gameplay.Items;
using DeadAlive.Gameplay.Player;
using DeadAlive.Gameplay.Survival;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Inventory
{
    [Serializable]
    public class PlayerInventorySave
    {
        public ContainerSaveData pockets;
        public List<int> equipSlots = new List<int>();
        public List<ItemSaveData> equipped = new List<ItemSaveData>();
        public List<ContainerSaveData> equippedContents = new List<ContainerSaveData>();
        public uint[] hotbar= new uint[PlayerInventory.HotbarSize];
        public int selected = -1;
    }

    public struct EquipmentSnapshot : INetworkSerializable
    {
        public uint pocketsId;
        public ItemInstance[] slots;
        public uint[] hotbar;
        public int selected;
        public uint openedContainer;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref pocketsId);
            s.SerializeValue(ref selected);
            s.SerializeValue(ref openedContainer);
            int n = slots?.Length ?? 0;
            s.SerializeValue(ref n);
            if (s.IsReader) slots = new ItemInstance[n];
            for (int i = 0; i < n; i++) slots[i].NetworkSerialize(s);
            int h = hotbar?.Length ?? 0;
            s.SerializeValue(ref h);
            if (s.IsReader) hotbar = new uint[h];
            for (int i = 0; i < h; i++) s.SerializeValue(ref hotbar[i]);
        }
    }

    /// <summary>
    /// Server-authoritative player inventory: pockets, equipment (with their own storage), hotbar and the currently
    /// opened world container. Clients send requests; the server validates and pushes snapshots to the owner.
    /// </summary>
    public class PlayerInventory : NetworkBehaviour
    {
        public const int HotbarSize = 5;
        public const int SlotCount = 9; // EquipSlot enum size
        private static readonly EquipSlot[] AutoPlaceOrder = { EquipSlot.Torso, EquipSlot.Legs, EquipSlot.Vest, EquipSlot.Belt, EquipSlot.Back };

        [Header("References")]
        [SerializeField] private PlayerCharacter _player;
        [SerializeField] private SurvivalStats _stats;

        [Header("Settings")]
        [SerializeField] private Vector2Int _pocketsSize = new Vector2Int(4, 2);
        [Tooltip("Max distance to an opened container/ground item (m).")]
        [SerializeField] private float _accessRange = 3f;
        [Tooltip("Items given to a fresh character.")]
        [SerializeField] private ItemDefinition[] _starterKit;

        private readonly NetworkVariable<ushort> _heldDefIndex = new NetworkVariable<ushort>(ushort.MaxValue);

        // ---- Server state ----
        private GridContainer _pockets;
        private readonly ItemInstance[] _equipped = new ItemInstance[SlotCount];
        private readonly uint[] _hotbar = new uint[HotbarSize];
        private int _selected = -1;
        private uint _openedContainer;
        private bool _equipmentDirty;

        // ---- Client cache ----
        private readonly Dictionary<uint, ContainerSnapshot> _clientContainers = new Dictionary<uint, ContainerSnapshot>();
        private EquipmentSnapshot _clientEquipment;

        public static PlayerInventory Local { get; private set; }
        public event Action ClientInventoryChanged;
        public event Action<uint> ClientContainerOpened;
        public event Action ClientContainerClosed;
        /// <summary>Owner: short feedback text (e.g. "No space").</summary>
        public event Action<string> ClientMessage;

        public IReadOnlyDictionary<uint, ContainerSnapshot> ClientContainers => _clientContainers;
        public EquipmentSnapshot ClientEquipment => _clientEquipment;
        public ItemDefinition HeldDefinition => _heldDefIndex.Value == ushort.MaxValue ? null : ItemDatabase.Active?.Get(_heldDefIndex.Value);
        public float ClientWeight { get; private set; }
        public float ClientCapacity { get; private set; }

        private ContainerService Service => ContainerService.Instance;

        #region Lifecycle
        public override void OnNetworkSpawn()
        {
            if (IsOwner) Local = this;
            if (!IsServer) return;
            _pockets = Service.CreateContainer(Service.AllocateUid(), _pocketsSize.x, _pocketsSize.y, "Pockets");
            Service.ContainerChanged += OnServerContainerChanged;
            _equipmentDirty = true;
        }

        public override void OnNetworkDespawn()
        {
            if (Local == this) Local = null;
            if (IsServer && Service != null) Service.ContainerChanged -= OnServerContainerChanged;
        }

        /// <summary>Server: give the starter kit to a brand new character.</summary>
        public void ServerGiveStarterKit()
        {
            if (_starterKit == null) return;
            foreach (var def in _starterKit)
            {
                if (def == null) continue;
                var item = Service.CreateItem(def, 1, UnityEngine.Random.Range(0.6f, 1f), UnityEngine.Random.Range(0.3f, 0.7f));
                if (def.equipSlot != EquipSlot.None && _equipped[(int)def.equipSlot].IsEmpty) { _equipped[(int)def.equipSlot] = item; continue; }
                if (!ServerTryAddItem(ref item)) Service.DestroyItem(item);
                else if (def.isMeleeWeapon || def.HasTag(ItemTag.LightSource)) AssignFirstFreeHotbar(item.uid);
            }
            _equipmentDirty = true;
        }

        private void AssignFirstFreeHotbar(uint uid)
        {
            for (int i = 0; i < HotbarSize; i++) if (_hotbar[i] == 0) { _hotbar[i] = uid; return; }
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned) return;
            if (_openedContainer != 0 && !IsInRange(_openedContainer)) ServerCloseContainer();
            if (_equipmentDirty)
            {
                _equipmentDirty = false;
                RefreshHeld();
                PushEquipment();
                UpdateWeight();
            }
        }
        #endregion

        #region Server queries
        public GridContainer Pockets => _pockets;
        public ItemInstance GetEquipped(EquipSlot s) => _equipped[(int)s];
        public uint OpenedContainer => _openedContainer;

        /// <summary>Containers carried by the player (pockets + equipped storage).</summary>
        public IEnumerable<GridContainer> CarriedContainers()
        {
            if (_pockets != null) yield return _pockets;
            foreach (var slot in AutoPlaceOrder)
            {
                var it = _equipped[(int)slot];
                if (it.IsEmpty) continue;
                var c = Service.Get(it.uid);
                if (c != null) yield return c;
            }
        }

        private bool IsCarried(uint containerId)
        {
            foreach (var c in CarriedContainers()) if (c.Id == containerId) return true;
            return false;
        }

        private bool IsInRange(uint containerId)
        {
            if (!Service.TryGetAccessPoint(containerId, out var p)) return false;
            return Vector3.Distance(p, transform.position + Vector3.up) <= _accessRange + 0.5f;
        }

        private bool CanAccess(uint containerId)
        {
            if (containerId == 0) return false;
            if (IsCarried(containerId)) return true;
            if (containerId == _openedContainer && IsInRange(containerId)) return true;
            // Nested containers (e.g. backpack lying inside the opened container).
            var opened = Service.Get(_openedContainer);
            return opened != null && opened.Contains(containerId) && IsInRange(_openedContainer);
        }

        public bool TryFindCarried(uint uid, out GridContainer container, out GridEntry entry)
        {
            foreach (var c in CarriedContainers())
                if (c.TryGet(uid, out entry)) { container = c; return true; }
            container = null; entry = default;
            return false;
        }

        public bool HasToolTag(ItemTag tags)
        {
            if (tags == ItemTag.None) return true;
            foreach (var c in CarriedContainers())
                foreach (var e in c.Entries)
                {
                    var d = e.item.Def;
                    if (d != null && (d.tags & tags) != 0) return true;
                }
            return false;
        }

        public ItemInstance GetHeldItem()
        {
            if (_selected < 0 || _hotbar[_selected] == 0) return ItemInstance.Empty;
            return TryFindCarried(_hotbar[_selected], out _, out var e) ? e.item : ItemInstance.Empty;
        }

        /// <summary>Hotbar items (light sources etc.).</summary>
        public IEnumerable<ItemInstance> HotbarItems()
        {
            for (int i = 0; i < HotbarSize; i++)
                if (_hotbar[i] != 0 && TryFindCarried(_hotbar[i], out _, out var e)) yield return e.item;
        }

        public bool ServerUpdateItem(ItemInstance item)
        {
            foreach (var c in CarriedContainers()) if (c.Update(item)) return true;
            return false;
        }
        #endregion

        #region Server mutations
        public bool ServerTryAddItem(ref ItemInstance item)
        {
            foreach (var c in CarriedContainers())
            {
                if (item.count == 0) return true;
                if (c.TryAutoPlace(ref item) == 0) return true;
            }
            return item.count == 0;
        }

        public void ServerOpenContainer(uint containerId)
        {
            var c = Service.Get(containerId);
            if (c == null) return;
            if (_openedContainer != 0 && _openedContainer != containerId) ServerCloseContainer();
            _openedContainer = containerId;
            PushContainer(c);
            foreach (var e in c.Entries) { var nested = Service.Get(e.item.uid); if (nested != null) PushContainer(nested); }
            _equipmentDirty = true;
            OpenContainerRpc(containerId);
        }

        public void ServerCloseContainer()
        {
            if (_openedContainer == 0) return;
            _openedContainer = 0;
            _equipmentDirty = true;
            CloseContainerClientRpc();
        }

        /// <summary>Server: pick up a world item into a specific spot (toContainer != 0) or auto-place.</summary>
        public bool ServerPickup(WorldItem wi, uint toContainer, int x, int y, bool rotated, bool auto)
        {
            if (wi == null || wi.Item.IsEmpty) return false;
            if (Vector3.Distance(wi.transform.position, transform.position) > _accessRange + 0.5f) return false;
            var item = wi.Item;
            if (auto || toContainer == 0)
            {
                var copy = item;
                // If the item is picked up whole (incl. container), keep its uid; partial stacks get new instances on merge.
                if (ServerTryAddItem(ref copy)) { wi.ServerConsume(); _equipmentDirty = true; return true; }
                if (copy.count < item.count) { wi.ServerSetCount(copy.count); _equipmentDirty = true; }
                Message("Not enough space");
                return false;
            }
            if (!CanAccess(toContainer)) return false;
            var target = Service.Get(toContainer);
            if (target == null || target.Id == item.uid) return false;
            if (target.TryPlace(item, x, y, rotated)) { wi.ServerConsume(); _equipmentDirty = true; return true; }
            Message("Doesn't fit there");
            return false;
        }

        /// <summary>Server: moves everything (pockets contents + equipped items) into a target container; overflow is dropped.</summary>
        public void ServerDropAllInto(GridContainer target)
        {
            var toMove = new List<ItemInstance>();
            foreach (var e in _pockets.Entries) toMove.Add(e.item);
            _pockets.Clear();
            for (int i = 0; i < SlotCount; i++)
            {
                if (_equipped[i].IsEmpty) continue;
                toMove.Add(_equipped[i]);
                _equipped[i] = ItemInstance.Empty;
            }
            for (int i = 0; i < HotbarSize; i++) _hotbar[i] = 0;
            _selected = -1;
            foreach (var it in toMove)
            {
                var item = it;
                if (target != null && target.TryAutoPlace(ref item) == 0) continue;
                WorldItemService.Instance?.Spawn(item, transform.position + Vector3.up * 0.8f + UnityEngine.Random.insideUnitSphere * 0.3f, Quaternion.identity);
            }
            _equipmentDirty = true;
        }

        public void ServerClearAll()
        {
            foreach (var e in _pockets.Entries) Service.DestroyItem(e.item);
            _pockets.Clear();
            for (int i = 0; i < SlotCount; i++) { if (!_equipped[i].IsEmpty) Service.DestroyItem(_equipped[i]); _equipped[i] = ItemInstance.Empty; }
            for (int i = 0; i < HotbarSize; i++) _hotbar[i] = 0;
            _selected = -1;
            _equipmentDirty = true;
        }

        private void DropToWorld(ItemInstance item)
        {
            Vector3 pos = transform.position + transform.forward * 0.6f + Vector3.up * 1.1f;
            WorldItemService.Instance?.Spawn(item, pos, Quaternion.Euler(0, UnityEngine.Random.Range(0, 360f), 0), transform.forward * 1.5f);
            NoiseRequest(2f);
        }

        private void NoiseRequest(float radius) =>
            Core.NoiseSystem.Emit(new Core.NoiseEvent(transform.position, radius, Core.NoiseType.Impact, gameObject));

        private void RefreshHeld()
        {
            var held = GetHeldItem();
            ushort idx = held.IsEmpty ? ushort.MaxValue : held.defIndex;
            if (_heldDefIndex.Value != idx) _heldDefIndex.Value = idx;
        }

        private void UpdateWeight()
        {
            float w = 0f;
            foreach (var e in _pockets.Entries) w += Service.WeightOf(e.item);
            float capacity = _stats != null ? _stats.Config.baseCarryCapacityKg : 25f;
            for (int i = 0; i < SlotCount; i++)
            {
                if (_equipped[i].IsEmpty) continue;
                w += Service.WeightOf(_equipped[i]);
                var d = _equipped[i].Def;
                if (d != null) capacity += d.carryBonusKg;
            }
            if (_stats != null) _stats.ServerSetCarry(w, capacity);
            WeightRpc(w, capacity);
        }

        private void OnServerContainerChanged(uint id)
        {
            if (IsCarried(id) || id == _openedContainer || IsNestedInOpened(id))
            {
                var c = Service.Get(id);
                if (c != null) PushContainer(c);
                _equipmentDirty = true;
            }
        }

        private bool IsNestedInOpened(uint id)
        {
            var opened = Service.Get(_openedContainer);
            return opened != null && opened.Contains(id);
        }

        private void PushContainer(GridContainer c) => SyncContainerRpc(c.ToSnapshot());

        private void PushEquipment()
        {
            var snap = new EquipmentSnapshot
            {
                pocketsId = _pockets.Id,
                slots = (ItemInstance[])_equipped.Clone(),
                hotbar = (uint[])_hotbar.Clone(),
                selected = _selected,
                openedContainer = _openedContainer
            };
            SyncEquipmentRpc(snap);
            foreach (var c in CarriedContainers()) PushContainer(c);
        }

        private void Message(string text) => MessageRpc(text);
        #endregion

        #region Client → Server requests
        public void RequestMove(uint from, uint uid, uint to, int x, int y, bool rotated) => MoveItemRpc(from, uid, to, (byte)x, (byte)y, rotated);
        public void RequestEquip(uint from, uint uid) => EquipRpc(from, uid);
        public void RequestUnequip(EquipSlot slot, uint to, int x, int y, bool rotated, bool auto) => UnequipRpc((byte)slot, to, (byte)x, (byte)y, rotated, auto);
        public void RequestDrop(uint from, uint uid, int amount) => DropRpc(from, uid, (ushort)amount);
        public void RequestDropEquipped(EquipSlot slot) => DropEquippedRpc((byte)slot);
        public void RequestUse(uint from, uint uid) => UseItemRpc(from, uid);
        public void RequestSplit(uint from, uint uid) => SplitRpc(from, uid);
        public void RequestSetHotbar(int index, uint uid) => SetHotbarRpc((byte)index, uid);
        public void RequestSelectHotbar(int index) => SelectHotbarRpc((sbyte)index);
        public void RequestCloseContainer() => CloseContainerRpc();
        public void RequestPickup(WorldItem wi, uint to, int x, int y, bool rotated, bool auto) => PickupRpc(new NetworkObjectReference(wi.NetworkObject), to, (byte)x, (byte)y, rotated, auto);
        public void RequestDropHeld() => DropHeldRpc();

        [Rpc(SendTo.Server)]
        private void MoveItemRpc(uint from, uint uid, uint to, byte x, byte y, bool rotated)
        {
            if (!CanAccess(from) || !CanAccess(to) || to == uid) return;
            var src = Service.Get(from); var dst = Service.Get(to);
            if (src == null || dst == null || !src.TryGet(uid, out var entry)) return;
            if (IsDescendant(to, uid)) return; // can't put a backpack into itself

            if (src == dst) { if (!src.Move(uid, x, y, rotated)) TryMergeAt(src, entry, x, y); _equipmentDirty = true; return; }
            if (dst.CanPlace(entry.item, x, y, rotated))
            {
                src.Remove(uid, out _);
                dst.TryPlace(entry.item, x, y, rotated);
            }
            else if (!TryMergeAt(dst, entry, x, y, src)) Message("Doesn't fit there");
            _equipmentDirty = true;
        }

        private bool IsDescendant(uint containerId, uint itemUid)
        {
            if (containerId == itemUid) return true;
            var c = Service.Get(itemUid);
            if (c == null) return false;
            foreach (var e in c.Entries) if (IsDescendant(containerId, e.item.uid)) return true;
            return false;
        }

        /// <summary>Merge a stack into a same-type stack located at (x,y).</summary>
        private bool TryMergeAt(GridContainer dst, GridEntry moving, int x, int y, GridContainer src = null)
        {
            var def = moving.item.Def;
            if (def == null || !def.IsStackable) return false;
            foreach (var e in dst.Entries)
            {
                if (e.item.uid == moving.item.uid || e.item.defIndex != moving.item.defIndex) continue;
                var s = dst.SizeOf(e.item, e.rotated);
                if (x < e.x || y < e.y || x >= e.x + s.x || y >= e.y + s.y) continue;
                int space = def.maxStack - e.item.count;
                if (space <= 0) return false;
                int add = Mathf.Min(space, moving.item.count);
                var target = e.item; target.count = (ushort)(target.count + add);
                dst.Update(target);
                var rest = moving.item; rest.count = (ushort)(rest.count - add);
                var owner = src ?? dst;
                if (rest.count == 0) owner.Remove(rest.uid, out _); else owner.Update(rest);
                return true;
            }
            return false;
        }

        [Rpc(SendTo.Server)]
        private void EquipRpc(uint from, uint uid)
        {
            if (!CanAccess(from)) return;
            var src = Service.Get(from);
            if (src == null || !src.TryGet(uid, out var entry)) return;
            var def = entry.item.Def;
            if (def == null || def.equipSlot == EquipSlot.None) return;
            int slot = (int)def.equipSlot;
            var previous = _equipped[slot];
            src.Remove(uid, out _);
            _equipped[slot] = entry.item;
            if (!previous.IsEmpty)
            {
                var p = previous;
                if (!src.TryPlace(p, entry.x, entry.y, entry.rotated) && !ServerTryAddItem(ref p)) DropToWorld(p);
            }
            _equipmentDirty = true;
        }

        [Rpc(SendTo.Server)]
        private void UnequipRpc(byte slot, uint to, byte x, byte y, bool rotated, bool auto)
        {
            if (slot >= SlotCount || _equipped[slot].IsEmpty) return;
            var item = _equipped[slot];
            _equipped[slot] = ItemInstance.Empty; // remove first so its own storage isn't a valid target
            bool placed = false;
            if (!auto && CanAccess(to) && to != item.uid)
            {
                var dst = Service.Get(to);
                placed = dst != null && dst.TryPlace(item, x, y, rotated);
            }
            if (!placed)
            {
                var copy = item;
                placed = ServerTryAddItem(ref copy);
            }
            if (!placed) { _equipped[slot] = item; Message("Not enough space"); }
            _equipmentDirty = true;
        }

        [Rpc(SendTo.Server)]
        private void DropRpc(uint from, uint uid, ushort amount)
        {
            if (!CanAccess(from)) return;
            var src = Service.Get(from);
            if (src == null || !src.TryGet(uid, out var entry)) return;
            var item = entry.item;
            if (amount > 0 && amount < item.count)
            {
                var rest = item; rest.count = (ushort)(item.count - amount);
                src.Update(rest);
                item = Service.CloneForSplit(item, amount);
            }
            else src.Remove(uid, out _);
            ClearHotbarRef(uid);
            DropToWorld(item);
            _equipmentDirty = true;
        }

        [Rpc(SendTo.Server)]
        private void DropEquippedRpc(byte slot)
        {
            if (slot >= SlotCount || _equipped[slot].IsEmpty) return;
            var item = _equipped[slot];
            _equipped[slot] = ItemInstance.Empty;
            DropToWorld(item);
            _equipmentDirty = true;
        }

        [Rpc(SendTo.Server)]
        private void DropHeldRpc()
        {
            var held = GetHeldItem();
            if (held.IsEmpty || !TryFindCarried(held.uid, out var c, out _)) return;
            c.Remove(held.uid, out _);
            ClearHotbarRef(held.uid);
            DropToWorld(held);
            _equipmentDirty = true;
        }

        [Rpc(SendTo.Server)]
        private void SplitRpc(uint from, uint uid)
        {
            if (!CanAccess(from)) return;
            var src = Service.Get(from);
            if (src == null || !src.TryGet(uid, out var entry) || entry.item.count < 2) return;
            int half = entry.item.count / 2;
            var split = Service.CloneForSplit(entry.item, half);
            if (!src.TryFindSpot(split, out int x, out int y, out bool rot)) { Message("No space to split"); return; }
            var rest = entry.item; rest.count = (ushort)(rest.count - half);
            src.Update(rest);
            src.TryPlace(split, x, y, rot);
        }

        [Rpc(SendTo.Server)]
        private void UseItemRpc(uint from, uint uid)
        {
            if (!CanAccess(from) || _stats == null || _stats.IsDead) return;
            var src = Service.Get(from);
            if (src == null || !src.TryGet(uid, out var entry)) return;
            var item = entry.item;
            var def = item.Def;
            if (def == null) return;

            if (def.HasTag(ItemTag.Battery)) { UseBattery(src, item); return; }
            if (def.HasTag(ItemTag.Sleepable)) { TrySleep(); return; }
            if (!def.consumable) return;
            if (!HasToolTag(def.requiredToolTags)) { Message($"Requires a {DescribeTags(def.requiredToolTags)}"); return; }
            if (def.effect.stopsBleeding > 0 && _stats.Wounds == 0 && def.effect.health <= 0f) { Message("You are not bleeding"); return; }

            var fx = def.effect;
            _stats.ServerModify(StatType.Hunger, fx.hunger);
            _stats.ServerModify(StatType.Thirst, fx.thirst);
            _stats.ServerModify(StatType.Health, fx.health);
            _stats.ServerModify(StatType.Stamina, fx.stamina);
            _stats.ServerModify(StatType.Fatigue, fx.fatigue);
            _stats.ServerModify(StatType.BodyTemp, fx.bodyTemp);
            for (int i = 0; i < fx.stopsBleeding; i++) _stats.ServerRemoveWound();
            if (fx.sicknessChance > 0f && UnityEngine.Random.value < fx.sicknessChance)
                Message("Your stomach turns... (sickness – Milestone 3)");

            item.count--;
            if (item.count == 0)
            {
                src.Remove(uid, out _);
                ClearHotbarRef(uid);
                if (def.leavesItem != null)
                {
                    var left = Service.CreateItem(def.leavesItem, 1);
                    if (!src.TryPlace(left, entry.x, entry.y, entry.rotated) && !ServerTryAddItem(ref left)) DropToWorld(left);
                }
            }
            else src.Update(item);
            _equipmentDirty = true;
        }

        private void UseBattery(GridContainer src, ItemInstance battery)
        {
            ItemInstance best = ItemInstance.Empty;
            float lowest = float.MaxValue;
            foreach (var c in CarriedContainers())
                foreach (var e in c.Entries)
                {
                    var d = e.item.Def;
                    if (d == null || d.maxCharge <= 0f || d.HasTag(ItemTag.Battery)) continue;
                    if (e.item.charge / d.maxCharge < lowest) { lowest = e.item.charge / d.maxCharge; best = e.item; }
                }
            if (best.IsEmpty) { Message("Nothing to put the battery in"); return; }
            best.charge = best.Def.maxCharge;
            ServerUpdateItem(best);
            battery.count--;
            if (battery.count == 0) { src.Remove(battery.uid, out _); ClearHotbarRef(battery.uid); }
            else src.Update(battery);
            Message($"Replaced battery in {best.Def.displayName}");
            _equipmentDirty = true;
        }

        /// <summary>Server: start sleeping if no infected are close.</summary>
        public void TrySleep()
        {
            if (_stats == null) return;
            var hits = Physics.OverlapSphere(transform.position, 20f, LayerMask.GetMask("Zombie"));
            if (hits.Length > 0) { Message("You can't sleep with the infected nearby"); return; }
            if (_stats.Get(StatType.Fatigue) < 20f) { Message("You are not tired"); return; }
            _stats.ServerSetSleeping(true);
            Message("You fall asleep... (move to wake up)");
        }

        private static string DescribeTags(ItemTag t) => t.HasFlag(ItemTag.CanOpener) ? "can opener or knife" : t.ToString().ToLower();

        [Rpc(SendTo.Server)]
        private void SetHotbarRpc(byte index, uint uid)
        {
            if (index >= HotbarSize) return;
            if (uid != 0 && !TryFindCarried(uid, out _, out _)) return;
            for (int i = 0; i < HotbarSize; i++) if (_hotbar[i] == uid) _hotbar[i] = 0;
            _hotbar[index] = uid;
            _equipmentDirty = true;
        }

        [Rpc(SendTo.Server)]
        private void SelectHotbarRpc(sbyte index)
        {
            _selected = index < 0 || index >= HotbarSize || _selected == index ? -1 : index;
            _equipmentDirty = true;
        }

        [Rpc(SendTo.Server)]
        private void CloseContainerRpc() => ServerCloseContainer();

        [Rpc(SendTo.Server)]
        private void PickupRpc(NetworkObjectReference wiRef, uint to, byte x, byte y, bool rotated, bool auto)
        {
            if (!wiRef.TryGet(out var no)) return;
            ServerPickup(no.GetComponent<WorldItem>(), to, x, y, rotated, auto);
        }

        private void ClearHotbarRef(uint uid)
        {
            for (int i = 0; i < HotbarSize; i++) if (_hotbar[i] == uid) _hotbar[i] = 0;
        }
        #endregion

        #region Server → Owner sync
        [Rpc(SendTo.Owner)]
        private void SyncContainerRpc(ContainerSnapshot snap)
        {
            _clientContainers[snap.id] = snap;
            ClientInventoryChanged?.Invoke();
        }

        [Rpc(SendTo.Owner)]
        private void SyncEquipmentRpc(EquipmentSnapshot snap)
        {
            _clientEquipment = snap;
            ClientInventoryChanged?.Invoke();
        }

        [Rpc(SendTo.Owner)]
        private void WeightRpc(float weight, float capacity)
        {
            ClientWeight = weight;
            ClientCapacity = capacity;
            ClientInventoryChanged?.Invoke();
        }

        [Rpc(SendTo.Owner)]
        private void OpenContainerRpc(uint id) => ClientContainerOpened?.Invoke(id);

        [Rpc(SendTo.Owner)]
        private void CloseContainerClientRpc() => ClientContainerClosed?.Invoke();

        [Rpc(SendTo.Owner)]
        private void MessageRpc(string text) => ClientMessage?.Invoke(text);

        public bool TryGetClientContainer(uint id, out ContainerSnapshot snap) => _clientContainers.TryGetValue(id, out snap);

        /// <summary>Client: find an item and its container in the client cache.</summary>
        public bool TryFindClientItem(uint uid, out uint containerId, out GridEntry entry)
        {
            foreach (var kv in _clientContainers)
            {
                if (kv.Value.entries == null) continue;
                foreach (var e in kv.Value.entries)
                    if (e.item.uid == uid) { containerId = kv.Key; entry = e; return true; }
            }
            containerId = 0; entry = default;
            return false;
        }
        #endregion

        #region Save
        public PlayerInventorySave CaptureState()
        {
            var s = new PlayerInventorySave { pockets = Service.CaptureContainer(_pockets), selected = _selected, hotbar = (uint[])_hotbar.Clone() };
            for (int i = 0; i < SlotCount; i++)
            {
                if (_equipped[i].IsEmpty) continue;
                s.equipSlots.Add(i);
                s.equipped.Add(Service.CaptureItem(_equipped[i]));
                s.equippedContents.Add(Service.CaptureItemContents(_equipped[i]) ?? new ContainerSaveData());
            }
            return s;
        }

        public void RestoreState(PlayerInventorySave s)
        {
            if (!IsServer || s == null) return;
            if (s.pockets != null) Service.RestoreInto(_pockets, s.pockets);
            for (int i = 0; i < s.equipSlots.Count && i < s.equipped.Count; i++)
            {
                int slot = s.equipSlots[i];
                if (slot < 0 || slot >= SlotCount) continue;
                var contents = s.equippedContents != null && i < s.equippedContents.Count ? s.equippedContents[i] : null;
                _equipped[slot] = Service.RestoreItem(s.equipped[i], contents);
            }
            if (s.hotbar != null) for (int i = 0; i < HotbarSize && i < s.hotbar.Length; i++) _hotbar[i] = s.hotbar[i];
            _selected = s.selected;
            _equipmentDirty = true;
        }
        #endregion
    }
}
