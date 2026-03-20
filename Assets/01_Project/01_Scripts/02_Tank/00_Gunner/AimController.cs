using System;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;

/*
**Unity 에디터에서 연결하는 법**

1. 조준경 역할의 GameObject에 `AimController` 컴포넌트 추가
2. Inspector 설정:
   - `Turret Yaw Transform` → 포탑 좌우 회전 오브젝트
   - `Barrel Pitch Transform` → 포신 상하 회전 오브젝트
   - `Aim Input Action` → XR Input Actions에서 thumbstick 축 연결
3. 발사 버튼의 UnityEvent → `AimController.TryFire()` 연결

---

**LJY(GunnerHUD)와 3/13 합의할 내용**

현재 HUD에 노출되는 데이터:
*/
namespace IronSarcophagus.Tank.Gunner
{
    /// <summary>
    /// 포수 조준 컨트롤러 (NetworkBehaviour).
    /// 소유 클라이언트(Owner)가 XR 입력을 읽어 NetworkVariable로 Yaw/Pitch를 동기화하고,
    /// 발사 요청은 Rpc(SendTo.Server) → Rpc(SendTo.ClientsAndHost) 를 통해 모든 클라이언트에 전파한다.
    /// </summary>
    public class AimController : NetworkBehaviour
    {
        // ─────────────────────────────────────────────────
        // Inspector
        // ─────────────────────────────────────────────────
        [Header("References")]
        [Tooltip("회전시킬 조준경 Transform (포탑 수평 + 포신 수직 별도 설정 가능)")]
        [SerializeField] private Transform _turretYawTransform;   // 수평 회전 (좌우)
        [SerializeField] private Transform _barrelPitchTransform; // 수직 회전 (상하)

        [Header("Locomotion Lock")]
        [Tooltip("Grab해야 이동이 가능해지는 오브젝트 (포수석 핸들 등)")]
        [SerializeField] private XRGrabInteractable _locomotionGrabTarget;

        [Header("Input Actions")]
        [SerializeField] private InputActionReference _aimInputAction;  // XR thumbstick / 조준 축
        [SerializeField] private InputActionReference _fireInputAction; // XR trigger / 발사

        [Header("Sensitivity")]
        [SerializeField] private float _yawSpeed   = 30f; // 수평 회전 속도 (도/초)
        [SerializeField] private float _pitchSpeed = 20f; // 수직 회전 속도 (도/초)

        [Header("Clamp")]
        [SerializeField] private float _pitchMin = -10f;  // 포신 최소 각도
        [SerializeField] private float _pitchMax =  25f;  // 포신 최대 각도

        // ─────────────────────────────────────────────────
        // Network Variables — 모든 클라이언트에 동기화
        // ─────────────────────────────────────────────────
        private readonly NetworkVariable<float> _netYaw = new(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        private readonly NetworkVariable<float> _netPitch = new(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        /// <summary>장전 완료 상태. FireSystem에서 설정, HUD가 읽는다. Owner만 쓰기 가능.</summary>
        private readonly NetworkVariable<bool> _netIsLoaded = new(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        // ─────────────────────────────────────────────────
        // Public — HUD / FireSystem 이 읽는 데이터
        //   (3/13 LJY 합의 후 인터페이스 확정)
        // ─────────────────────────────────────────────────

        /// <summary>현재 포탑 수평 각도 (도). GunnerHUD가 읽는다.</summary>
        public float CurrentYaw   => _netYaw.Value;

        /// <summary>현재 포신 수직 각도 (도). GunnerHUD가 읽는다.</summary>
        public float CurrentPitch => _netPitch.Value;

        /// <summary>장전 완료 상태. FireSystem에서 설정, HUD가 읽는다.</summary>
        public bool IsLoaded
        {
#if UNITY_EDITOR
            get => IsSpawned ? _netIsLoaded.Value : _editorIsLoaded;
            set
            {
                if (IsSpawned) { if (IsOwner) _netIsLoaded.Value = value; }
                else _editorIsLoaded = value;
            }
#else
            get => _netIsLoaded.Value;
            set { if (IsOwner) _netIsLoaded.Value = value; }
#endif
        }

        /// <summary>
        /// 발사 요청 이벤트. FireSystem이 구독한다.
        /// ServerRpc → ClientRpc 경로로 모든 클라이언트에서 발생.
        ///   TODO (3/13 합의): 인자 타입 확정 (탄종 enum 등 추가 가능)
        /// </summary>
        public event Action OnFireRequested;

        // ─────────────────────────────────────────────────
        // Private
        // ─────────────────────────────────────────────────
        private Vector2 _aimInput;
        private bool _isGrabbed;
#if UNITY_EDITOR
        private bool _editorIsLoaded; // NGO 미실행 시 IsLoaded 대용
#endif

        // ─────────────────────────────────────────────────
        // NetworkBehaviour Lifecycle
        // ─────────────────────────────────────────────────
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            _locomotionGrabTarget.trackPosition = false;
            _locomotionGrabTarget.trackRotation = false;
            _locomotionGrabTarget.throwOnDetach = false;
            
            _netYaw.OnValueChanged   += OnYawChanged;
            _netPitch.OnValueChanged += OnPitchChanged;

            // 비소유 클라이언트는 입력을 처리하지 않는다
            if (!IsOwner)
            {
                if (_aimInputAction != null)  _aimInputAction.action.Disable();
                if (_fireInputAction != null) _fireInputAction.action.Disable();
            }
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            _netYaw.OnValueChanged   -= OnYawChanged;
            _netPitch.OnValueChanged -= OnPitchChanged;
        }

        private void OnYawChanged(float _, float next)
        {
            if (_turretYawTransform != null)
                _turretYawTransform.localRotation = Quaternion.Euler(0f, next, 0f);
        }

        private void OnPitchChanged(float _, float next)
        {
            if (_barrelPitchTransform != null)
                _barrelPitchTransform.localRotation = Quaternion.Euler(next, 0f, 0f);
        }

        // ─────────────────────────────────────────────────
        // Unity Lifecycle
        // ─────────────────────────────────────────────────
        private void OnEnable()
        {
            if (_aimInputAction != null)
                _aimInputAction.action.Enable();

            if (_fireInputAction != null)
            {
                _fireInputAction.action.Enable();
                _fireInputAction.action.performed += OnFirePerformed;
            }

            if (_locomotionGrabTarget != null)
            {
                _locomotionGrabTarget.selectEntered.AddListener(OnLocomotionGrabbed);
                _locomotionGrabTarget.selectExited.AddListener(OnLocomotionReleased);
            }
        }

        private void OnDisable()
        {
            if (_aimInputAction != null)
                _aimInputAction.action.Disable();

            if (_fireInputAction != null)
            {
                _fireInputAction.action.performed -= OnFirePerformed;
                _fireInputAction.action.Disable();
            }

            if (_locomotionGrabTarget != null)
            {
                _locomotionGrabTarget.selectEntered.RemoveListener(OnLocomotionGrabbed);
                _locomotionGrabTarget.selectExited.RemoveListener(OnLocomotionReleased);
            }
        }

        private void Start()
        {
            // 초기 상태: Grab 전 thumbstick = 플레이어 회전 (Turn 활성)
            // Grab 시 SetTurnEnabled(false) → thumbstick이 조준에 독점
        }

        private void Update()
        {
#if UNITY_EDITOR
            // New Input System 키보드 API 사용 (레거시 Input.GetKey는 이 프로젝트에서 동작 안 함)
            // NGO 미실행 시 IsOwner=false / _isGrabbed=false 가드를 우회하기 위해 가드 앞에 배치
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
            {
                // L: 장전 상태 토글 (NGO 미실행 시 _editorIsLoaded 사용)
                if (kb.lKey.wasPressedThisFrame)
                {
                    IsLoaded = !IsLoaded;
                    Debug.Log($"[Editor] IsLoaded = {IsLoaded}");
                }

                // 스페이스: 강제 발사 (NGO 없이 직접 이벤트 발행 — IsOwner/Rpc 경로 우회)
                // NetworkVariable 쓰기보다 먼저 체크해야 NGO 미실행 시 예외로 중단되지 않음
                if (kb.spaceKey.wasPressedThisFrame)
                    OnFireRequested?.Invoke();

                float keyYaw   = (kb.rightArrowKey.isPressed ? 1f : 0f)
                                - (kb.leftArrowKey.isPressed  ? 1f : 0f);
                float keyPitch = (kb.downArrowKey.isPressed  ? 1f : 0f)
                                - (kb.upArrowKey.isPressed    ? 1f : 0f);

                _netYaw.Value += keyYaw * _yawSpeed * Time.deltaTime;
                if (_turretYawTransform != null)
                    _turretYawTransform.localRotation = Quaternion.Euler(0f, _netYaw.Value, 0f);

                _netPitch.Value = Mathf.Clamp(
                    _netPitch.Value + keyPitch * _pitchSpeed * Time.deltaTime, _pitchMin, _pitchMax);
                if (_barrelPitchTransform != null)
                    _barrelPitchTransform.localRotation = Quaternion.Euler(_netPitch.Value, 0f, 0f);
            }
#endif

            // 소유 클라이언트만 입력을 처리한다
            if (!IsOwner) return;
            if (!_isGrabbed) return;

            ReadInput();
            RotateTurret();
        }

        // ─────────────────────────────────────────────────
        // Locomotion Lock
        // ─────────────────────────────────────────────────
        private void OnLocomotionGrabbed(SelectEnterEventArgs args)
        {
            if (!IsOwner) return;
            var origin = args.interactorObject.transform.GetComponentInParent<XROrigin>();
            if (origin == null) return;
            _isGrabbed = true;
            SetTurnEnabled(origin, false); // thumbstick → 조준 전용, 플레이어 회전 차단
        }

        private void OnLocomotionReleased(SelectExitEventArgs args)
        {
            if (!IsOwner) return;
            var origin = args.interactorObject.transform.GetComponentInParent<XROrigin>();
            if (origin == null) return;
            _isGrabbed = false;            // AimController 비활성
            SetTurnEnabled(origin, true);  // thumbstick → 플레이어 회전 복원
        }

        /// <summary>
        /// XROrigin 하위의 회전 Provider(Snap/Continuous Turn)만 활성/비활성.
        /// Grab 중 썸스틱을 조준에 독점 사용하기 위해 호출.
        /// </summary>
        private static void SetTurnEnabled(XROrigin origin, bool enabled)
        {
            foreach (var p in origin.GetComponentsInChildren<ContinuousTurnProvider>(includeInactive: true))
                p.enabled = enabled;
            foreach (var p in origin.GetComponentsInChildren<SnapTurnProvider>(includeInactive: true))
                p.enabled = enabled;
        }

        // ─────────────────────────────────────────────────
        // Input
        // ─────────────────────────────────────────────────
        private void OnFirePerformed(InputAction.CallbackContext _) => TryFire();

        private void ReadInput()
        {
            if (_aimInputAction != null)
                _aimInput = _aimInputAction.action.ReadValue<Vector2>();
        }

        // ─────────────────────────────────────────────────
        // Rotation
        // ─────────────────────────────────────────────────
        private void RotateTurret()
        {
            // Owner가 직접 NetworkVariable을 갱신 → OnValueChanged로 모든 클라이언트에 동기화
            _netYaw.Value += _aimInput.x * _yawSpeed * Time.deltaTime;
            if (_turretYawTransform != null)
                _turretYawTransform.localRotation = Quaternion.Euler(0f, _netYaw.Value, 0f);

            _netPitch.Value = Mathf.Clamp(
                _netPitch.Value - _aimInput.y * _pitchSpeed * Time.deltaTime, _pitchMin, _pitchMax);
            if (_barrelPitchTransform != null)
                _barrelPitchTransform.localRotation = Quaternion.Euler(_netPitch.Value, 0f, 0f);
        }

        // ─────────────────────────────────────────────────
        // Public API
        // ─────────────────────────────────────────────────

        /// <summary>
        /// 발사 버튼 입력 시 호출 (XR Interaction → UnityEvent 또는 InputAction으로 연결).
        /// Owner → Server → ClientsAndHost 경로로 모든 클라이언트의 OnFireRequested를 발생시킨다.
        /// </summary>
        public void TryFire()
        {
            if (!IsLoaded) return;
            FireServerRpc();
        }

        [Rpc(SendTo.Server)]
        private void FireServerRpc()
        {
            FireClientRpc();
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void FireClientRpc()
        {
            OnFireRequested?.Invoke();
        }

        /// <summary>
        /// 포탑 각도를 즉시 지정값으로 리셋 (씬 초기화 등에서 사용).
        /// </summary>
        public void ResetAim(float yaw = 0f, float pitch = 0f)
        {
            _netYaw.Value   = yaw;
            _netPitch.Value = pitch;
        }
    }
}
