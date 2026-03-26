using System;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;
using IronSarcophagus.Network;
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
        [Tooltip("민감도 조절 입력 — 오른쪽 썸스틱 Y축 (Grab 중에만 동작)")]
        [SerializeField] private InputActionReference _sensitivityInputAction;
        [SerializeField] private float _sensitivityMin  = 0.25f;
        [SerializeField] private float _sensitivityMax  = 4f;
        [SerializeField] private float _sensitivityStep = 1.5f; // 초당 변화량

        [Header("Zoom")]
        [Tooltip("줌 인 버튼 — XRI Left Interaction / ZoomIn (X버튼)")]
        [SerializeField] private InputActionReference _zoomInAction;
        [Tooltip("줌 아웃 버튼 — XRI Left Interaction / ZoomOut (Y버튼)")]
        [SerializeField] private InputActionReference _zoomOutAction;
        [Tooltip("배율 적용 카메라 — 없으면 줌 시각 효과 없이 수치만 변경")]
        [SerializeField] private Camera _scopeCamera;

        [Header("Clamp")]
        [SerializeField] private float _pitchMin = -10f;  // 포신 최소 각도
        [SerializeField] private float _pitchMax =  25f;  // 포신 최대 각도

        [Header("Load Indicator")]
        [Tooltip("장전 상태를 색으로 표시할 Renderer (초록 = 장전완료, 빨강 = 미장전)")]
        [SerializeField] private Renderer _loadIndicatorRenderer;

        // ─────────────────────────────────────────────────
        // Network Variables — 모든 클라이언트에 동기화
        // ─────────────────────────────────────────────────
        private readonly NetworkVariable<float> _netYaw = new(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        private readonly NetworkVariable<float> _netPitch = new(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        /// <summary>장전 완료 상태. BarrelLoader(서버)가 쓰고, HUD/FireSystem이 읽는다.</summary>
        private readonly NetworkVariable<bool> _netIsLoaded = new(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // ─────────────────────────────────────────────────
        // Public — HUD / FireSystem 이 읽는 데이터
        //   (3/13 LJY 합의 후 인터페이스 확정)
        // ─────────────────────────────────────────────────

        /// <summary>현재 포탑 수평 각도 (도). GunnerHUD가 읽는다.</summary>
        public float CurrentYaw   => _netYaw.Value;

        /// <summary>현재 포신 수직 각도 (도). GunnerHUD가 읽는다.</summary>
        public float CurrentPitch => _netPitch.Value;

        /// <summary>현재 민감도 배율. GunnerHUD가 읽는다.</summary>
        public float CurrentSensitivity => _sensitivityMultiplier;

        /// <summary>현재 줌 배율 (1 / 2 / 4). GunnerHUD가 읽는다.</summary>
        public float CurrentZoom => k_zoomLevels[_zoomIndex];

        /// <summary>장전 완료 상태. FireSystem에서 설정, HUD가 읽는다.</summary>
        public bool IsLoaded
        {
#if UNITY_EDITOR
            get => IsSpawned ? _netIsLoaded.Value : _editorIsLoaded;
            set
            {
                if (IsSpawned) { if (IsServer) _netIsLoaded.Value = value; }
                else _editorIsLoaded = value;
            }
#else
            get => IsSpawned ? _netIsLoaded.Value : false;
            set { if (IsSpawned && IsServer) _netIsLoaded.Value = value; }
#endif
        }

        /// <summary>
        /// 발사 요청 이벤트. FireSystem이 구독한다.
        /// ServerRpc → ClientRpc 경로로 모든 클라이언트에서 발생.
        ///   TODO (3/13 합의): 인자 타입 확정 (탄종 enum 등 추가 가능)
        /// </summary>
        public event Action OnFireRequested;

        /// <summary>민감도 변경 시 발생 — GunnerHUD가 구독하여 텍스트 갱신.</summary>
        public event Action<float> OnSensitivityChanged;

        /// <summary>줌 배율 변경 시 발생 — GunnerHUD가 구독하여 텍스트 갱신.</summary>
        public event Action<float> OnZoomChanged;

        // ─────────────────────────────────────────────────
        // Private
        // ─────────────────────────────────────────────────
        private static readonly float[] k_zoomLevels = { 1f, 2f, 4f };

        private Vector2 _aimInput;
        private bool    _isGrabbed;
        private XROrigin _cachedOrigin;
        private float   _sensitivityMultiplier = 1f;
        private int     _zoomIndex             = 0;
        private float   _baseFOV               = 60f;
#if UNITY_EDITOR
        private bool _editorIsLoaded; // NGO 미실행 시 IsLoaded 대용
        [Header("Debug (Editor Only)")]
        [SerializeField] private BallisticCalc _debugBallisticCalc;
        [SerializeField] private AmmoData      _debugAmmoData;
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
            
            _netYaw.OnValueChanged      += OnYawChanged;
            _netPitch.OnValueChanged    += OnPitchChanged;
            _netIsLoaded.OnValueChanged += OnIsLoadedChanged;
            UpdateLoadIndicator(_netIsLoaded.Value);

            if (RoleSync.Instance != null)
            {
                RoleSync.Instance.OnLocalRoleChanged += OnRoleSyncRoleChanged;
                if (RoleSync.Instance.LocalRole != RoleSync.StationRole.Gunner)
                {
                    if (_aimInputAction != null)  _aimInputAction.action.Disable();
                    if (_fireInputAction != null) _fireInputAction.action.Disable();
                }
            }
            else
            {
                // RoleSync가 아직 스폰되지 않은 경우 — 입력 비활성화 후 준비될 때 재구독
                if (_aimInputAction != null)  _aimInputAction.action.Disable();
                if (_fireInputAction != null) _fireInputAction.action.Disable();
                StartCoroutine(WaitForRoleSync());
            }
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            StopAllCoroutines();
            _netYaw.OnValueChanged      -= OnYawChanged;
            _netPitch.OnValueChanged    -= OnPitchChanged;
            _netIsLoaded.OnValueChanged -= OnIsLoadedChanged;

            if (RoleSync.Instance != null)
                RoleSync.Instance.OnLocalRoleChanged -= OnRoleSyncRoleChanged;
        }

        private void OnRoleSyncRoleChanged(RoleSync.StationRole newRole)
        {
            if (newRole == RoleSync.StationRole.Gunner)
            {
                if (_aimInputAction  != null) _aimInputAction.action.Enable();
                if (_fireInputAction != null) _fireInputAction.action.Enable();
            }
            else
            {
                if (_isGrabbed && _cachedOrigin != null) SetTurnEnabled(_cachedOrigin, true);
                _isGrabbed = false;
                if (_aimInputAction  != null) _aimInputAction.action.Disable();
                if (_fireInputAction != null) _fireInputAction.action.Disable();
            }
        }

        private System.Collections.IEnumerator WaitForRoleSync()
        {
            yield return new UnityEngine.WaitUntil(() => RoleSync.Instance != null);
            RoleSync.Instance.OnLocalRoleChanged += OnRoleSyncRoleChanged;
            OnRoleSyncRoleChanged(RoleSync.Instance.LocalRole);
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

        private void OnIsLoadedChanged(bool _, bool next) => UpdateLoadIndicator(next);

        private void UpdateLoadIndicator(bool loaded)
        {
            if (_loadIndicatorRenderer == null) return;
            _loadIndicatorRenderer.material.color = loaded ? Color.green : Color.red;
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

            if (_sensitivityInputAction != null)
                _sensitivityInputAction.action.Enable();

            if (_zoomInAction != null)
            {
                _zoomInAction.action.Enable();
                _zoomInAction.action.performed += OnZoomInPerformed;
            }
            if (_zoomOutAction != null)
            {
                _zoomOutAction.action.Enable();
                _zoomOutAction.action.performed += OnZoomOutPerformed;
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

            if (_sensitivityInputAction != null)
                _sensitivityInputAction.action.Disable();

            if (_zoomInAction != null)
            {
                _zoomInAction.action.performed -= OnZoomInPerformed;
                _zoomInAction.action.Disable();
            }
            if (_zoomOutAction != null)
            {
                _zoomOutAction.action.performed -= OnZoomOutPerformed;
                _zoomOutAction.action.Disable();
            }

            if (_locomotionGrabTarget != null)
            {
                _locomotionGrabTarget.selectEntered.RemoveListener(OnLocomotionGrabbed);
                _locomotionGrabTarget.selectExited.RemoveListener(OnLocomotionReleased);
            }
        }

        private void Start()
        {
            _baseFOV = _scopeCamera != null ? _scopeCamera.fieldOfView : 60f;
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
                    if (_debugBallisticCalc != null)
                        _debugBallisticCalc.SetAmmoData(IsLoaded ? _debugAmmoData : null);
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

            if (!_isGrabbed) return;

            ReadInput();
            RotateTurret();
            UpdateSensitivity();
        }

        // ─────────────────────────────────────────────────
        // Locomotion Lock
        // ─────────────────────────────────────────────────
        private void OnLocomotionGrabbed(SelectEnterEventArgs args)
        {
            if (RoleSync.Instance == null || RoleSync.Instance.LocalRole != RoleSync.StationRole.Gunner) return;
            // 로컬 XR 인터랙터가 잡은 경우에만 처리 (네트워크 전파 방어)
            var origin = args.interactorObject.transform.GetComponentInParent<XROrigin>();
            if (origin == null) return;

            _isGrabbed = true;
            _cachedOrigin = origin;
            SetTurnEnabled(_cachedOrigin, false);          // thumbstick → 조준 전용
        }

        private void OnLocomotionReleased(SelectExitEventArgs args)
        {
            if (!_isGrabbed) return;
            _isGrabbed = false; // origin 탐색 결과와 무관하게 즉시 해제

            var found = args.interactorObject.transform.GetComponentInParent<XROrigin>();
            if (found != null) _cachedOrigin = found;
            if (_cachedOrigin != null)
                SetTurnEnabled(_cachedOrigin, true);           // thumbstick → 플레이어 회전 복원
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
            float speed = _sensitivityMultiplier;
            _netYaw.Value += _aimInput.x * _yawSpeed * speed * Time.deltaTime;
            if (_turretYawTransform != null)
                _turretYawTransform.localRotation = Quaternion.Euler(0f, _netYaw.Value, 0f);

            _netPitch.Value = Mathf.Clamp(
                _netPitch.Value - _aimInput.y * _pitchSpeed * speed * Time.deltaTime, _pitchMin, _pitchMax);
            if (_barrelPitchTransform != null)
                _barrelPitchTransform.localRotation = Quaternion.Euler(_netPitch.Value, 0f, 0f);
        }

        private void UpdateSensitivity()
        {
            if (_sensitivityInputAction == null) return;
            float input = _sensitivityInputAction.action.ReadValue<Vector2>().y;
            if (Mathf.Abs(input) < 0.1f) return;

            float prev = _sensitivityMultiplier;
            _sensitivityMultiplier = Mathf.Clamp(
                _sensitivityMultiplier + input * _sensitivityStep * Time.deltaTime,
                _sensitivityMin, _sensitivityMax);

            if (!Mathf.Approximately(prev, _sensitivityMultiplier))
                OnSensitivityChanged?.Invoke(_sensitivityMultiplier);
        }

        private void OnZoomInPerformed(InputAction.CallbackContext _)
        {
            if (!_isGrabbed) return;
            _zoomIndex = (_zoomIndex + 1) % k_zoomLevels.Length;
            ApplyZoom();
        }

        private void OnZoomOutPerformed(InputAction.CallbackContext _)
        {
            if (!_isGrabbed) return;
            _zoomIndex = (_zoomIndex - 1 + k_zoomLevels.Length) % k_zoomLevels.Length;
            ApplyZoom();
        }

        private void ApplyZoom()
        {
            if (_scopeCamera != null)
                _scopeCamera.fieldOfView = _baseFOV / k_zoomLevels[_zoomIndex];
            OnZoomChanged?.Invoke(k_zoomLevels[_zoomIndex]);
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
            if (!_isGrabbed) return;
            if (!IsLoaded) return;
            FireServerRpc();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void FireServerRpc(RpcParams rpcParams = default)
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
            if (!IsOwner) return;
            _netYaw.Value   = yaw;
            _netPitch.Value = pitch;
        }
    }
}
