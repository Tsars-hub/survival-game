using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadAlive.Gameplay.Player
{
    /// <summary>Owner-only first/third person camera switching using two Cinemachine cameras.</summary>
    public class PlayerCameraRig : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private PlayerInputHandler _input;
        [SerializeField] private Unity.Cinemachine.CinemachineCamera _firstPersonCamera;
        [SerializeField] private Unity.Cinemachine.CinemachineCamera _thirdPersonCamera;
        [Tooltip("Body renderers hidden (shadows only) for the owner in first person.")]
        [SerializeField] private Renderer[] _bodyRenderers;

        [Header("Settings")]
        [SerializeField] private bool _startInFirstPerson = true;
        [SerializeField] private float _fieldOfView = 70f;

        public bool IsFirstPerson { get; private set; }
        public static Camera ActiveCamera => Camera.main;

        public override void OnNetworkSpawn()
        {
            _firstPersonCamera.gameObject.SetActive(IsOwner);
            _thirdPersonCamera.gameObject.SetActive(IsOwner);
            if (!IsOwner) return;
            ApplyFov();
            DeadAlive.Core.GameSettings.Changed += ApplyFov;
            _input.ToggleViewPressed += Toggle;
            SetView(_startInFirstPerson);
        }

        public override void OnNetworkDespawn()
        {
            DeadAlive.Core.GameSettings.Changed -= ApplyFov;
            if (IsOwner && _input != null) _input.ToggleViewPressed -= Toggle;
        }

        private void ApplyFov()
        {
            float fov = DeadAlive.Core.GameSettings.FieldOfView > 0f ? DeadAlive.Core.GameSettings.FieldOfView : _fieldOfView;
            _firstPersonCamera.Lens.FieldOfView = fov;
            _thirdPersonCamera.Lens.FieldOfView = fov;
        }

        private void Toggle() => SetView(!IsFirstPerson);

        public void SetView(bool firstPerson)
        {
            IsFirstPerson = firstPerson;
            _firstPersonCamera.Priority = firstPerson ? 20 : 5;
            _thirdPersonCamera.Priority = firstPerson ? 5 : 20;
            foreach (var r in _bodyRenderers)
                if (r != null) r.shadowCastingMode = firstPerson ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
        }
    }
}
