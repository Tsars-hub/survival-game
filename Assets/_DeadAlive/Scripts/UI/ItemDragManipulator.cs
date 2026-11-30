using DeadAlive.Gameplay.Items;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadAlive.UI
{
    public enum DragSource { Grid, Equipment, Ground, Hotbar }

    /// <summary>Data carried by a dragged item.</summary>
    public class DragPayload
    {
        public DragSource Source;
        public uint ContainerId;
        public int Slot;
        public ItemInstance Item;
        public bool Rotated;
        public WorldItem WorldItem;
    }

    /// <summary>Drop zone markers stored in VisualElement.userData.</summary>
    public class GridDropZone { public uint ContainerId; public int Width, Height; }
    public class EquipDropZone { public int Slot; }
    public class HotbarDropZone { public int Index; }
    public class GroundDropZone { }

    /// <summary>
    /// Drags an item element: a ghost follows the pointer on the drag layer; on release the view resolves the drop zone.
    /// Right-click opens a context menu, double-click quick-moves.
    /// </summary>
    public class ItemDragManipulator : PointerManipulator
    {
        private readonly InventoryView _view;
        private readonly DragPayload _payload;
        private VisualElement _ghost;
        private Vector2 _grabOffset;
        private bool _dragging;
        private int _pointerId = -1;
        private Vector2 _downPos;

        public ItemDragManipulator(InventoryView view, DragPayload payload)
        {
            _view = view;
            _payload = payload;
            activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse });
            activators.Add(new ManipulatorActivationFilter { button = MouseButton.RightMouse });
        }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<PointerDownEvent>(OnDown);
            target.RegisterCallback<PointerMoveEvent>(OnMove);
            target.RegisterCallback<PointerUpEvent>(OnUp);
            target.RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
            target.RegisterCallback<PointerEnterEvent>(OnEnter);
            target.RegisterCallback<PointerLeaveEvent>(OnLeave);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<PointerDownEvent>(OnDown);
            target.UnregisterCallback<PointerMoveEvent>(OnMove);
            target.UnregisterCallback<PointerUpEvent>(OnUp);
            target.UnregisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
            target.UnregisterCallback<PointerEnterEvent>(OnEnter);
            target.UnregisterCallback<PointerLeaveEvent>(OnLeave);
        }

        private void OnEnter(PointerEnterEvent e) { if (!_view.IsDragging) _view.ShowTooltip(_payload.Item, e.position); }
        private void OnLeave(PointerLeaveEvent e) => _view.HideTooltip();

        private void OnDown(PointerDownEvent e)
        {
            if (e.button == 1) { _view.ShowContextMenu(_payload, e.position); e.StopPropagation(); return; }
            if (e.button != 0) return;
            if (e.clickCount == 2) { _view.QuickMove(_payload); e.StopPropagation(); return; }
            _pointerId = e.pointerId;
            _downPos = e.position;
            _grabOffset = (Vector2)e.position - target.worldBound.position;
            target.CapturePointer(_pointerId);
            e.StopPropagation();
        }

        private void OnMove(PointerMoveEvent e)
        {
            if (_pointerId != e.pointerId || !target.HasPointerCapture(_pointerId)) return;
            if (!_dragging && Vector2.Distance(e.position, _downPos) > 4f) BeginDrag();
            if (_dragging) UpdateGhost(e.position);
            e.StopPropagation();
        }

        private void BeginDrag()
        {
            _dragging = true;
            _view.HideTooltip();
            _payload.Rotated = _payload.Source == DragSource.Grid && _payload.Rotated;
            _ghost = _view.CreateGhost(_payload);
            _ghost.usageHints = UsageHints.DynamicTransform;
            _view.BeginDrag(this, _payload);
        }

        private void UpdateGhost(Vector2 pointer)
        {
            if (_ghost == null) return;
            var local = _ghost.parent.WorldToLocal(pointer - _grabOffset);
            _ghost.style.translate = new StyleTranslate(new Translate(local.x, local.y));
            _view.UpdateDragHover(pointer - _grabOffset + new Vector2(_view.CellSize * 0.5f, _view.CellSize * 0.5f));
        }

        /// <summary>Called by the view when R is pressed during a drag.</summary>
        public void Rotate()
        {
            if (!_dragging || _ghost == null) return;
            _payload.Rotated = !_payload.Rotated;
            _view.ResizeGhost(_ghost, _payload);
        }

        private void OnUp(PointerUpEvent e)
        {
            if (_pointerId != e.pointerId) return;
            if (_dragging) _view.Drop(_payload, (Vector2)e.position - _grabOffset + new Vector2(_view.CellSize * 0.5f, _view.CellSize * 0.5f), e.position);
            EndDrag();
            if (target.HasPointerCapture(_pointerId)) target.ReleasePointer(_pointerId);
            e.StopPropagation();
        }

        private void OnCaptureOut(PointerCaptureOutEvent e) => EndDrag();

        private void EndDrag()
        {
            if (_ghost != null) _ghost.RemoveFromHierarchy();
            _ghost = null;
            if (_dragging) _view.EndDrag();
            _dragging = false;
            _pointerId = -1;
        }
    }
}
