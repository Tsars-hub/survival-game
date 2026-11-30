using System;
using DeadAlive.Core;
using DeadAlive.Gameplay.Input;
using UnityEngine;

namespace DeadAlive.Gameplay.Player
{
    /// <summary>
    /// Wraps the generated InputSystem_Actions for the local player. Gameplay input is suppressed while a UI panel has focus;
    /// UI toggles (Inventory, Pause) keep working.
    /// </summary>
    public class PlayerInputHandler : MonoBehaviour
    {
        private InputSystem_Actions _actions;

        public event Action InventoryPressed;
        public event Action PausePressed;
        public event Action MapPressed;
        public event Action ToggleViewPressed;
        public event Action FlashlightPressed;
        public event Action DropPressed;
        public event Action JumpPressed;
        public event Action CrouchPressed;
        public event Action AttackPressed;
        public event Action<int> HotbarPressed;

        public bool GameplayBlocked => UiFocus.HasFocus;
        public Vector2 Move => GameplayBlocked || _actions == null ? Vector2.zero : _actions.Player.Move.ReadValue<Vector2>();
        public Vector2 Look => GameplayBlocked || _actions == null ? Vector2.zero : _actions.Player.Look.ReadValue<Vector2>();
        public bool SprintHeld => !GameplayBlocked && _actions != null && _actions.Player.Sprint.IsPressed();
        public bool InteractHeld => !GameplayBlocked && _actions != null && _actions.Player.Interact.IsPressed();
        public bool InteractPressedThisFrame => !GameplayBlocked && _actions != null && _actions.Player.Interact.WasPressedThisFrame();
        public bool AttackHeld => !GameplayBlocked && _actions != null && _actions.Player.Attack.IsPressed();
        public bool AimBlockHeld => !GameplayBlocked && _actions != null && _actions.Player.AimBlock.IsPressed();
        /// <summary>True if the last look input came from a mouse (pixel deltas) rather than a stick.</summary>
        public bool LookIsMouse { get; private set; } = true;

        private void OnEnable()
        {
            _actions ??= new InputSystem_Actions();
            _actions.Player.Enable();
        }

        private void OnDisable() => _actions?.Player.Disable();

        private void OnDestroy() => _actions?.Dispose();

        private void Update()
        {
            if (_actions == null) return;
            var p = _actions.Player;
            var lookControl = p.Look.activeControl;
            if (lookControl != null) LookIsMouse = lookControl.device is UnityEngine.InputSystem.Pointer;

            if (p.Inventory.WasPressedThisFrame()) InventoryPressed?.Invoke();
            if (p.Pause.WasPressedThisFrame()) PausePressed?.Invoke();
            if (p.Map.WasPressedThisFrame()) MapPressed?.Invoke();
            if (GameplayBlocked) return;
            if (p.ToggleView.WasPressedThisFrame()) ToggleViewPressed?.Invoke();
            if (p.Flashlight.WasPressedThisFrame()) FlashlightPressed?.Invoke();
            if (p.Drop.WasPressedThisFrame()) DropPressed?.Invoke();
            if (p.Jump.WasPressedThisFrame()) JumpPressed?.Invoke();
            if (p.Crouch.WasPressedThisFrame()) CrouchPressed?.Invoke();
            if (p.Attack.WasPressedThisFrame()) AttackPressed?.Invoke();
            if (p.Hotbar1.WasPressedThisFrame()) HotbarPressed?.Invoke(0);
            if (p.Hotbar2.WasPressedThisFrame()) HotbarPressed?.Invoke(1);
            if (p.Hotbar3.WasPressedThisFrame()) HotbarPressed?.Invoke(2);
            if (p.Hotbar4.WasPressedThisFrame()) HotbarPressed?.Invoke(3);
            if (p.Hotbar5.WasPressedThisFrame()) HotbarPressed?.Invoke(4);
        }
    }
}
