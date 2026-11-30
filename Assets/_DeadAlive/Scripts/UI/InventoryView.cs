using System;
using System.Collections.Generic;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Items;
using DeadAlive.Gameplay.Player;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadAlive.UI
{
    /// <summary>
    /// Builds the inventory screen from the local player's client-side snapshots and turns drag/drop and
    /// context-menu actions into server requests. Pure presentation – the server stays authoritative.
    /// </summary>
    public class InventoryView
    {
        private static readonly EquipSlot[] SlotOrder = { EquipSlot.Head, EquipSlot.Torso, EquipSlot.Vest, EquipSlot.Back, EquipSlot.Belt, EquipSlot.Legs, EquipSlot.Feet, EquipSlot.Hands };

        private readonly VisualElement _root, _panel, _equipGrid, _invHotbar, _dragLayer;
        private readonly ScrollView _myStorage, _nearby;
        private readonly Label _weightLabel;
        private readonly VisualElement _weightFill;
        private readonly Action<uint, uint, ItemDefinition> _startUse;
        private VisualElement _tooltip, _contextMenu;
        private ItemDragManipulator _activeDrag;
        private float _groundRefreshTimer;
        private int _lastGroundHash;

        public float CellSize { get; } = 46f;
        public float GroundRadius { get; } = 2.5f;
        public bool IsDragging => _activeDrag != null;
        public bool IsOpen => !_panel.ClassListContains("hidden");
        private PlayerInventory Inv => PlayerInventory.Local;

        public InventoryView(VisualElement root, Action<uint, uint, ItemDefinition> startUse)
        {
            _root = root;
            _startUse = startUse;
            _panel = root.Q("inventory");
            _equipGrid = root.Q("equipGrid");
            _invHotbar = root.Q("invHotbar");
            _myStorage = root.Q<ScrollView>("myStorage");
            _nearby = root.Q<ScrollView>("nearby");
            _weightLabel = root.Q<Label>("weightLabel");
            _weightFill = root.Q("weightFill");
            _dragLayer = root.Q("dragLayer");
            _panel.RegisterCallback<PointerDownEvent>(_ => HideContextMenu());
        }

        public void SetOpen(bool open)
        {
            _panel.EnableInClassList("hidden", !open);
            if (!open) { HideTooltip(); HideContextMenu(); }
            else Rebuild();
        }

        public void Tick()
        {
            if (!IsOpen) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (_activeDrag != null && kb != null && kb.rKey.wasPressedThisFrame) _activeDrag.Rotate();
            _groundRefreshTimer -= Time.unscaledDeltaTime;
            if (_groundRefreshTimer <= 0f)
            {
                _groundRefreshTimer = 0.4f;
                int h = GroundHash();
                if (h != _lastGroundHash && !IsDragging) Rebuild();
            }
        }

        #region Build
        public void Rebuild()
        {
            var inv = Inv;
            if (inv == null || !IsOpen || IsDragging) return;
            var eq = inv.ClientEquipment;

            // Equipment
            _equipGrid.Clear();
            foreach (var slot in SlotOrder)
            {
                var el = new VisualElement { userData = new EquipDropZone { Slot = (int)slot } };
                el.AddToClassList("equip-slot");
                var item = eq.slots != null && (int)slot < eq.slots.Length ? eq.slots[(int)slot] : ItemInstance.Empty;
                if (item.IsEmpty)
                {
                    var l = new Label(slot.ToString()); l.AddToClassList("equip-slot-label");
                    el.Add(l);
                }
                else
                {
                    var ie = CreateItemElement(item, false, new DragPayload { Source = DragSource.Equipment, Slot = (int)slot, Item = item });
                    ie.style.left = 2; ie.style.top = 2; ie.style.right = 2; ie.style.bottom = 2;
                    el.Add(ie);
                }
                _equipGrid.Add(el);
            }

            // Hotbar
            _invHotbar.Clear();
            for (int i = 0; i < PlayerInventory.HotbarSize; i++)
            {
                var el = new VisualElement { userData = new HotbarDropZone { Index = i } };
                el.AddToClassList("hotbar-slot");
                var key = new Label((i + 1).ToString()); key.AddToClassList("hotbar-key"); el.Add(key);
                uint uid = eq.hotbar != null && i < eq.hotbar.Length ? eq.hotbar[i] : 0;
                if (uid != 0 && inv.TryFindClientItem(uid, out _, out var entry))
                {
                    var n = new Label(entry.item.Def?.displayName ?? "?"); n.AddToClassList("hotbar-name"); el.Add(n);
                }
                int index = i;
                el.RegisterCallback<PointerDownEvent>(e => { if (e.button == 1) inv.RequestSetHotbar(index, 0); });
                _invHotbar.Add(el);
            }

            // Carried storage
            _myStorage.Clear();
            if (inv.TryGetClientContainer(eq.pocketsId, out var pockets)) _myStorage.Add(BuildGrid(pockets, "Pockets"));
            if (eq.slots != null)
                foreach (var slot in SlotOrder)
                {
                    var it = eq.slots[(int)slot];
                    if (it.IsEmpty || !inv.TryGetClientContainer(it.uid, out var snap)) continue;
                    _myStorage.Add(BuildGrid(snap, it.Def != null ? it.Def.displayName : slot.ToString()));
                }

            // Nearby: opened container + ground
            _nearby.Clear();
            if (eq.openedContainer != 0 && inv.TryGetClientContainer(eq.openedContainer, out var opened))
            {
                _nearby.Add(BuildGrid(opened, string.IsNullOrEmpty(opened.label) ? "Container" : opened.label));
                if (opened.entries != null)
                    foreach (var e in opened.entries)
                        if (inv.TryGetClientContainer(e.item.uid, out var nested))
                            _nearby.Add(BuildGrid(nested, $"{e.item.Def?.displayName} (inside)"));
            }
            var groundTitle = new Label("Ground"); groundTitle.AddToClassList("section-title");
            _nearby.Add(groundTitle);
            var ground = new VisualElement { userData = new GroundDropZone() };
            ground.AddToClassList("ground-area");
            foreach (var wi in NearbyGroundItems())
            {
                var ie = CreateItemElement(wi.Item, false, new DragPayload { Source = DragSource.Ground, Item = wi.Item, WorldItem = wi });
                var s = wi.Item.Def != null ? wi.Item.Def.size : Vector2Int.one;
                ie.style.width = Mathf.Min(2, s.x) * CellSize; ie.style.height = Mathf.Min(2, s.y) * CellSize;
                ground.Add(ie);
            }
            _nearby.Add(ground);
            _lastGroundHash = GroundHash();

            // Weight
            float cap = Mathf.Max(1f, inv.ClientCapacity);
            _weightLabel.text = $"Weight {inv.ClientWeight:0.0} / {cap:0.0} kg";
            _weightFill.style.width = Length.Percent(Mathf.Clamp01(inv.ClientWeight / (cap * 1.5f)) * 100f);
            _weightFill.EnableInClassList("weight-fill--over", inv.ClientWeight > cap);
        }

        private VisualElement BuildGrid(ContainerSnapshot snap, string title)
        {
            var wrap = new VisualElement();
            var t = new Label($"{title}  ({snap.width}x{snap.height})"); t.AddToClassList("section-title");
            wrap.Add(t);
            var grid = new VisualElement { userData = new GridDropZone { ContainerId = snap.id, Width = snap.width, Height = snap.height } };
            grid.AddToClassList("grid");
            grid.style.width = snap.width * CellSize + 2;
            grid.style.height = snap.height * CellSize + 2;
            for (int y = 0; y < snap.height; y++)
                for (int x = 0; x < snap.width; x++)
                {
                    var c = new VisualElement { pickingMode = PickingMode.Ignore };
                    c.AddToClassList("grid-cell");
                    c.style.left = x * CellSize; c.style.top = y * CellSize; c.style.width = CellSize; c.style.height = CellSize;
                    grid.Add(c);
                }
            if (snap.entries != null)
                foreach (var e in snap.entries)
                {
                    var ie = CreateItemElement(e.item, e.rotated, new DragPayload { Source = DragSource.Grid, ContainerId = snap.id, Item = e.item, Rotated = e.rotated });
                    var size = SizeOf(e.item, e.rotated);
                    ie.style.left = e.x * CellSize + 1; ie.style.top = e.y * CellSize + 1;
                    ie.style.width = size.x * CellSize - 2; ie.style.height = size.y * CellSize - 2;
                    grid.Add(ie);
                }
            wrap.Add(grid);
            return wrap;
        }

        private VisualElement CreateItemElement(ItemInstance item, bool rotated, DragPayload payload)
        {
            var def = item.Def;
            var el = new VisualElement();
            el.AddToClassList("item");
            el.AddToClassList(CategoryClass(def));
            if (def != null && def.icon != null) el.style.backgroundImage = new StyleBackground(def.icon);
            var name = new Label(def != null ? def.displayName : "?") { pickingMode = PickingMode.Ignore };
            name.AddToClassList("item-name");
            el.Add(name);
            if (item.count > 1)
            {
                var c = new Label($"x{item.count}") { pickingMode = PickingMode.Ignore };
                c.AddToClassList("item-count");
                el.Add(c);
            }
            if (def != null && (def.maxCondition > 0f && def.isMeleeWeapon || def.maxCharge > 0f))
            {
                float v = def.maxCharge > 0f ? item.charge / def.maxCharge : item.condition / def.maxCondition;
                var bar = new VisualElement { pickingMode = PickingMode.Ignore };
                bar.AddToClassList("item-condition");
                bar.style.width = Length.Percent(Mathf.Clamp01(v) * 100f);
                el.Add(bar);
            }
            el.AddManipulator(new ItemDragManipulator(this, payload));
            return el;
        }

        public static string CategoryClass(ItemDefinition def)
        {
            if (def == null) return "item--tool";
            return def.category switch
            {
                ItemCategory.Food => "item--food",
                ItemCategory.Drink => "item--drink",
                ItemCategory.Medical => "item--medical",
                ItemCategory.MeleeWeapon => "item--weapon",
                ItemCategory.Firearm => "item--weapon",
                ItemCategory.Clothing => "item--clothing",
                ItemCategory.Backpack => "item--clothing",
                ItemCategory.Light => "item--light",
                ItemCategory.Material => "item--material",
                _ => "item--tool"
            };
        }

        private static Vector2Int SizeOf(ItemInstance item, bool rotated)
        {
            var s = item.Def != null ? item.Def.size : Vector2Int.one;
            return rotated ? new Vector2Int(s.y, s.x) : s;
        }

        private IEnumerable<WorldItem> NearbyGroundItems()
        {
            var player = PlayerCharacter.Local;
            if (player == null) yield break;
            foreach (var wi in WorldItem.All)
                if (wi != null && !wi.Item.IsEmpty && Vector3.Distance(wi.transform.position, player.transform.position) <= GroundRadius) yield return wi;
        }

        private int GroundHash()
        {
            int h = 17;
            foreach (var wi in NearbyGroundItems()) h = h * 31 + (int)wi.Item.uid + wi.Item.count;
            return h;
        }
        #endregion

        #region Drag & drop
        public VisualElement CreateGhost(DragPayload p)
        {
            var g = CreateItemElementVisualOnly(p.Item);
            g.pickingMode = PickingMode.Ignore;
            g.AddToClassList("item--dragging");
            ResizeGhost(g, p);
            _dragLayer.Add(g);
            return g;
        }

        private VisualElement CreateItemElementVisualOnly(ItemInstance item)
        {
            var el = new VisualElement();
            el.AddToClassList("item");
            el.AddToClassList(CategoryClass(item.Def));
            var name = new Label(item.Def != null ? item.Def.displayName : "?") { pickingMode = PickingMode.Ignore };
            name.AddToClassList("item-name");
            el.Add(name);
            return el;
        }

        public void ResizeGhost(VisualElement g, DragPayload p)
        {
            var s = SizeOf(p.Item, p.Rotated);
            g.style.width = s.x * CellSize - 2;
            g.style.height = s.y * CellSize - 2;
        }

        public void BeginDrag(ItemDragManipulator m, DragPayload p) => _activeDrag = m;

        public void EndDrag()
        {
            _activeDrag = null;
            Rebuild();
        }

        public void UpdateDragHover(Vector2 anchor) { }

        private object FindZone(Vector2 pointer, out VisualElement zoneElement)
        {
            var picked = _root.panel?.Pick(pointer);
            for (var e = picked; e != null; e = e.parent)
            {
                if (e.userData is GridDropZone || e.userData is EquipDropZone || e.userData is HotbarDropZone || e.userData is GroundDropZone)
                {
                    zoneElement = e;
                    return e.userData;
                }
            }
            zoneElement = null;
            return null;
        }

        /// <summary>Resolve the drop: anchor = top-left cell center of the dragged item; pointer = cursor.</summary>
        public void Drop(DragPayload p, Vector2 anchor, Vector2 pointer)
        {
            var inv = Inv;
            if (inv == null) return;
            var zone = FindZone(pointer, out var zoneEl);
            uint uid = p.Item.uid;
            switch (zone)
            {
                case GridDropZone g:
                {
                    var local = anchor - zoneEl.worldBound.position;
                    int x = Mathf.FloorToInt(local.x / CellSize), y = Mathf.FloorToInt(local.y / CellSize);
                    var size = SizeOf(p.Item, p.Rotated);
                    x = Mathf.Clamp(x, 0, Mathf.Max(0, g.Width - size.x));
                    y = Mathf.Clamp(y, 0, Mathf.Max(0, g.Height - size.y));
                    if (p.Source == DragSource.Grid) inv.RequestMove(p.ContainerId, uid, g.ContainerId, x, y, p.Rotated);
                    else if (p.Source == DragSource.Equipment) inv.RequestUnequip((EquipSlot)p.Slot, g.ContainerId, x, y, p.Rotated, false);
                    else if (p.Source == DragSource.Ground && p.WorldItem != null) inv.RequestPickup(p.WorldItem, g.ContainerId, x, y, p.Rotated, false);
                    break;
                }
                case EquipDropZone eqz:
                    if (p.Source == DragSource.Grid && p.Item.Def != null && (int)p.Item.Def.equipSlot == eqz.Slot) inv.RequestEquip(p.ContainerId, uid);
                    break;
                case HotbarDropZone hz:
                    if (p.Source == DragSource.Grid) inv.RequestSetHotbar(hz.Index, uid);
                    break;
                case GroundDropZone _:
                    DropToGround(p);
                    break;
                default:
                    // Released outside every panel = drop on the ground.
                    if (!_panel.worldBound.Contains(pointer)) DropToGround(p);
                    break;
            }
        }

        private void DropToGround(DragPayload p)
        {
            if (p.Source == DragSource.Grid) Inv.RequestDrop(p.ContainerId, p.Item.uid, 0);
            else if (p.Source == DragSource.Equipment) Inv.RequestDropEquipped((EquipSlot)p.Slot);
        }

        /// <summary>Double-click: carried → opened container, opened/ground → carried, equipment → carried.</summary>
        public void QuickMove(DragPayload p)
        {
            var inv = Inv;
            if (inv == null) return;
            var eq = inv.ClientEquipment;
            switch (p.Source)
            {
                case DragSource.Ground: inv.RequestPickup(p.WorldItem, 0, 0, 0, false, true); return;
                case DragSource.Equipment: inv.RequestUnequip((EquipSlot)p.Slot, 0, 0, 0, false, true); return;
            }
            bool fromCarried = p.ContainerId != eq.openedContainer && !IsNestedInOpened(p.ContainerId);
            var targets = new List<uint>();
            if (fromCarried) { if (eq.openedContainer != 0) targets.Add(eq.openedContainer); }
            else targets.AddRange(CarriedIds());
            foreach (var t in targets)
            {
                if (!inv.TryGetClientContainer(t, out var snap)) continue;
                if (FindSpot(snap, p.Item, out int x, out int y, out bool rot)) { inv.RequestMove(p.ContainerId, p.Item.uid, t, x, y, rot); return; }
            }
        }

        private bool IsNestedInOpened(uint containerId)
        {
            var inv = Inv;
            if (!inv.TryGetClientContainer(inv.ClientEquipment.openedContainer, out var opened) || opened.entries == null) return false;
            foreach (var e in opened.entries) if (e.item.uid == containerId) return true;
            return false;
        }

        private IEnumerable<uint> CarriedIds()
        {
            var eq = Inv.ClientEquipment;
            yield return eq.pocketsId;
            if (eq.slots == null) yield break;
            foreach (var slot in SlotOrder) if (!eq.slots[(int)slot].IsEmpty) yield return eq.slots[(int)slot].uid;
        }

        private static bool FindSpot(ContainerSnapshot snap, ItemInstance item, out int fx, out int fy, out bool frot)
        {
            for (int r = 0; r < 2; r++)
            {
                bool rot = r == 1;
                var s = SizeOf(item, rot);
                for (int y = 0; y <= snap.height - s.y; y++)
                    for (int x = 0; x <= snap.width - s.x; x++)
                    {
                        bool free = true;
                        if (snap.entries != null)
                            foreach (var e in snap.entries)
                            {
                                var es = SizeOf(e.item, e.rotated);
                                if (x < e.x + es.x && x + s.x > e.x && y < e.y + es.y && y + s.y > e.y) { free = false; break; }
                            }
                        if (free) { fx = x; fy = y; frot = rot; return true; }
                    }
            }
            fx = fy = 0; frot = false;
            return false;
        }
        #endregion

        #region Tooltip & context menu
        public void ShowTooltip(ItemInstance item, Vector2 pos)
        {
            HideTooltip();
            var def = item.Def;
            if (def == null) return;
            _tooltip = new VisualElement { pickingMode = PickingMode.Ignore };
            _tooltip.AddToClassList("tooltip");
            var title = new Label(def.displayName) { pickingMode = PickingMode.Ignore }; title.AddToClassList("label"); _tooltip.Add(title);
            string details = $"{def.category} • {def.weightKg * item.count:0.00} kg • {def.rarity}";
            if (def.maxCondition > 0f && (def.isMeleeWeapon || def.equipSlot != EquipSlot.None)) details += $"\nCondition {item.condition / def.maxCondition * 100f:0}%";
            if (def.maxCharge > 0f) details += $"\nCharge {item.charge / def.maxCharge * 100f:0}%";
            if (def.consumable)
            {
                var fx = def.effect;
                if (fx.hunger != 0) details += $"\nFood {fx.hunger:+0;-0}";
                if (fx.thirst != 0) details += $"\nWater {fx.thirst:+0;-0}";
                if (fx.health != 0) details += $"\nHealth {fx.health:+0;-0}";
                if (fx.stopsBleeding > 0) details += "\nStops bleeding";
            }
            if (def.isMeleeWeapon) details += $"\nDamage {def.melee.damage:0} • Reach {def.melee.reach:0.0} m";
            if (def.HasContainer) details += $"\nStorage {def.containerSize.x}x{def.containerSize.y}";
            if (def.carryBonusKg > 0) details += $"\n+{def.carryBonusKg:0} kg capacity";
            if (!string.IsNullOrEmpty(def.description)) details += $"\n\n{def.description}";
            var body = new Label(details) { pickingMode = PickingMode.Ignore }; body.AddToClassList("label-dim"); _tooltip.Add(body);
            var local = _dragLayer.WorldToLocal(pos + new Vector2(16, 16));
            _tooltip.style.left = local.x; _tooltip.style.top = local.y;
            _dragLayer.Add(_tooltip);
        }

        public void HideTooltip()
        {
            _tooltip?.RemoveFromHierarchy();
            _tooltip = null;
        }

        public void ShowContextMenu(DragPayload p, Vector2 pos)
        {
            HideContextMenu();
            HideTooltip();
            var inv = Inv;
            var def = p.Item.Def;
            if (inv == null || def == null) return;
            _contextMenu = new VisualElement();
            _contextMenu.AddToClassList("context-menu");

            if (p.Source == DragSource.Grid)
            {
                if (def.consumable || def.HasTag(ItemTag.Battery) || def.HasTag(ItemTag.Sleepable))
                    AddMenu(def.HasTag(ItemTag.Sleepable) ? "Sleep" : def.HasTag(ItemTag.Battery) ? "Insert battery" : def.GetUseVerb(),
                        () => _startUse(p.ContainerId, p.Item.uid, def));
                if (def.equipSlot != EquipSlot.None) AddMenu($"Equip ({def.equipSlot})", () => inv.RequestEquip(p.ContainerId, p.Item.uid));
                for (int i = 0; i < PlayerInventory.HotbarSize; i++) { int idx = i; if (i < 3 || def.isMeleeWeapon || def.HasTag(ItemTag.LightSource)) AddMenu($"Hotbar {i + 1}", () => inv.RequestSetHotbar(idx, p.Item.uid)); }
                if (p.Item.count > 1) AddMenu("Split stack", () => inv.RequestSplit(p.ContainerId, p.Item.uid));
                AddMenu("Drop", () => inv.RequestDrop(p.ContainerId, p.Item.uid, 0));
            }
            else if (p.Source == DragSource.Equipment)
            {
                AddMenu("Unequip", () => inv.RequestUnequip((EquipSlot)p.Slot, 0, 0, 0, false, true));
                AddMenu("Drop", () => inv.RequestDropEquipped((EquipSlot)p.Slot));
            }
            else if (p.Source == DragSource.Ground)
            {
                AddMenu("Pick up", () => inv.RequestPickup(p.WorldItem, 0, 0, 0, false, true));
            }

            var local = _dragLayer.WorldToLocal(pos);
            _contextMenu.style.left = local.x; _contextMenu.style.top = local.y;
            _dragLayer.pickingMode = PickingMode.Position;
            _dragLayer.RegisterCallback<PointerDownEvent>(OnDragLayerDown);
            _dragLayer.Add(_contextMenu);
        }

        private void OnDragLayerDown(PointerDownEvent e)
        {
            if (_contextMenu != null && !_contextMenu.worldBound.Contains(e.position)) HideContextMenu();
        }

        private void AddMenu(string text, Action action)
        {
            var b = new Button(() => { action(); HideContextMenu(); }) { text = text };
            b.AddToClassList("context-btn");
            _contextMenu.Add(b);
        }

        public void HideContextMenu()
        {
            if (_contextMenu == null) return;
            _contextMenu.RemoveFromHierarchy();
            _contextMenu = null;
            _dragLayer.pickingMode = PickingMode.Ignore;
            _dragLayer.UnregisterCallback<PointerDownEvent>(OnDragLayerDown);
        }
        #endregion
    }
}
