// ============================================================
// [유니티 설정 방법]
//
// 1. Tank 산하 임의 오브젝트에 Add Component > TankDriver
//    → NetworkObject가 자동으로 함께 추가됩니다.
//
// 2. 인스펙터 설정
//    ┌─ References ─────────────────────────────────────────┐
//    │  Camera Switcher     : 씬의 CameraSwitcher 컴포넌트  │
//    │  Tank Root           : 전차 루트 Transform (이동)    │
//    │  Tank Body           : 전차 바디 Transform (좌우회전)│
//    │  Handle Interactable : 조종수 핸들의                 │
//    │                        XRGrabInteractable 컴포넌트   │
//    └──────────────────────────────────────────────────────┘
//    ┌─ Input Actions ──────────────────────────────────────┐
//    │  Move Input Action : Vector2 액션 (XR Thumbstick)   │
//    │    Y축(위/아래) → 전차 루트 전진/후진               │
//    │    X축(좌/우)   → 전차 바디 좌/우 회전              │
//    │    (예: XRI LeftHand/Primary2DAxis)                  │
//    └──────────────────────────────────────────────────────┘
//    ┌─ Drive Settings ─────────────────────────────────────┐
//    │  Move Speed     : 전차 이동 속도 (m/s)               │
//    │  Turn Speed     : 전차 회전 속도 (deg/s)             │
//    │  Input Deadzone : 스틱 데드존 (기본 0.08)            │
//    └──────────────────────────────────────────────────────┘
//    ┌─ Events (선택) ──────────────────────────────────────┤
//    │  On Drive Started : 핸들 잡을 때 (카메라 전환 연결)  │
//    │  On Drive Stopped : 핸들 놓을 때 (카메라 복귀 연결)  │
//    └──────────────────────────────────────────────────────┘
//
// 3. CameraSwitcher 이벤트 연결 (Inspector)
//    On Drive Started → CameraSwitcher.SwitchDriverView
//    On Drive Stopped → CameraSwitcher.SwitchPlayerView
//
// 4. 핸들 오브젝트 설정
//    XRGrabInteractable > Movement Type : Instantaneous 권장
//    trackPosition / trackRotation / throwOnDetach : OnNetworkSpawn에서 자동 false 처리
//
// 5. 입력 축 (_moveInputAction 하나로 통합)
//    Thumbstick Y(위/아래) → 전진(+1) / 후진(-1) — Tank Root(this) 이동
//    Thumbstick X(좌/우)   → 우회전(+1) / 좌회전(-1) — Tank Body 회전
//    핸들을 잡은 동안에만 액션이 활성화됩니다.
// ============================================================

using IronSarcophagus.Network;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// Tank 산하 오브젝트에 부착. _tankRoot/_tankBody/_handleInteractable을 참조로 받아 조종 입력을 처리한다.
    ///
    /// 흐름:
    ///   핸들 Grab → CameraSwitcher.SwitchDriverView + 액션 활성화
    ///   입력 변화 시 → SetInputRpc(서버 입력 상태 갱신)
    ///   서버 Update  → 저장된 입력으로 _tankRoot 이동 / _tankBody 회전
    ///   핸들 Release → SetInputRpc(0,0) + CameraSwitcher.SwitchPlayerView
    ///   위치/회전 동기화는 Tank Root/Body의 NetworkTransform이 담당.
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    public class TankDriver : NetworkBehaviour
    {
        // ─── 참조 ─────────────────────────────────────────────
        [Header("References")]
        [SerializeField] private CameraSwitcher _cameraSwitcher;
        [SerializeField] private Transform _tankRoot;          // 이동 대상
        [SerializeField] private Transform _tankBody;          // 회전 대상 (바디만)
        [SerializeField] private XRGrabInteractable _handleInteractable; // 조종 핸들

        // ─── 입력 액션 ────────────────────────────────────────
        [Header("Input Actions")]
        [SerializeField] private InputActionReference _moveInputAction; // XR Thumbstick Vector2

        // ─── 설정값 ───────────────────────────────────────────
        [Header("Drive Settings")]
        [SerializeField] private float _moveSpeed = 5f;
        [SerializeField] private float _turnSpeed = 60f;
        [SerializeField, Range(0f, 0.3f)] private float _inputDeadzone = 0.08f;
        [SerializeField] private float _accelTime = 1.5f;  // 0→MaxSpeed 도달 시간 (초)
        [SerializeField] private float _decelTime = 0.5f;  // MaxSpeed→0 도달 시간 (초)

        // ─── 이벤트 ──────────────────────────────────────────
        [Header("Events")]
        public UnityEvent onDriveStarted;
        public UnityEvent onDriveStopped;

        // ─── 내부 상태 ────────────────────────────────────────
        private bool _isDriving;
        private float _lastMoveInput;
        private float _lastTurnInput;
        private XROrigin _cachedOrigin;

        // 서버 전용: 마지막으로 수신한 입력값 (매 프레임 이동에 사용)
        private float _serverMoveInput;
        private float _serverTurnInput;
        private float _currentSpeed; // 가속/감속이 적용된 현재 속도 (m/s)

        public bool  IsDriving    => _isDriving;
        /// <summary>현재 이동 속도 (m/s). 양수=전진, 음수=후진. DriverHUDController 폴링용.</summary>
        public float CurrentSpeed => _currentSpeed;
        /// <summary>최대 이동 속도 (m/s). 속도 게이지 비율 계산용.</summary>
        public float MaxSpeed     => _moveSpeed;

        // ─── 생애주기 ─────────────────────────────────────────
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            // 핸들은 고정 오브젝트 — 손을 따라 움직이지 않습니다.
            _handleInteractable.trackPosition = false;
            _handleInteractable.trackRotation = false;
            _handleInteractable.throwOnDetach  = false;

            _handleInteractable.selectEntered.AddListener(OnHandleGrabbed);
            _handleInteractable.selectExited.AddListener(OnHandleReleased);

            if (RoleSync.Instance != null)
                RoleSync.Instance.OnLocalRoleChanged += OnRoleSyncRoleChanged;
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            if (_handleInteractable != null)
            {
                _handleInteractable.selectEntered.RemoveListener(OnHandleGrabbed);
                _handleInteractable.selectExited.RemoveListener(OnHandleReleased);
            }

            if (RoleSync.Instance != null)
                RoleSync.Instance.OnLocalRoleChanged -= OnRoleSyncRoleChanged;

            SetActionsEnabled(false);
        }

        private void Update()
        {
            // 클라이언트: 입력이 바뀔 때만 RPC로 서버에 전달
            if (_isDriving)
            {
                Vector2 stick = ReadActionVector2(_moveInputAction);

                float moveInput = Mathf.Abs(stick.y) > _inputDeadzone ? Mathf.Clamp(stick.y, -1f, 1f) : 0f;
                float turnInput = Mathf.Abs(stick.x) > _inputDeadzone ? Mathf.Clamp(stick.x, -1f, 1f) : 0f;

                if (!Mathf.Approximately(moveInput, _lastMoveInput) ||
                    !Mathf.Approximately(turnInput, _lastTurnInput))
                {
                    _lastMoveInput = moveInput;
                    _lastTurnInput = turnInput;
                    SetInputRpc(moveInput, turnInput);
                }
            }

            // 서버: 저장된 입력으로 매 프레임 이동 적용
            if (!IsServer) return;

            if (_tankRoot != null && _tankBody != null)
            {
                float targetSpeed = _serverMoveInput * _moveSpeed;
                bool isDecelerating = Mathf.Abs(targetSpeed) < Mathf.Abs(_currentSpeed)
                                   || (targetSpeed != 0f && Mathf.Sign(targetSpeed) != Mathf.Sign(_currentSpeed));
                float rate = isDecelerating ? _moveSpeed / _decelTime : _moveSpeed / _accelTime;
                _currentSpeed = Mathf.MoveTowards(_currentSpeed, targetSpeed, rate * Time.deltaTime);

                _tankRoot.Translate(_tankBody.forward * (_currentSpeed * Time.deltaTime), Space.World);
            }

            if (_tankBody != null)
                _tankBody.Rotate(Vector3.up, _serverTurnInput * _turnSpeed * Time.deltaTime, Space.Self);
        }

        // ─── XR 이벤트 ────────────────────────────────────────
        private void OnHandleGrabbed(SelectEnterEventArgs args)
        {
            if (RoleSync.Instance == null || RoleSync.Instance.LocalRole != RoleSync.StationRole.Driver) return;
            // 로컬 XR 인터랙터가 잡은 경우에만 처리 (네트워크 전파 방어)
            var origin = args.interactorObject.transform.GetComponentInParent<XROrigin>();
            if (origin == null) return;

            _isDriving    = true;
            _cachedOrigin = origin;
            SetActionsEnabled(true);
            SetLocomotionEnabled(origin, false);

            _cameraSwitcher?.SwitchDriverView();
            onDriveStarted.Invoke();
        }

        private void OnHandleReleased(SelectExitEventArgs args)
        {
            // 실제 운전 중인 경우에만 처리 (Gunner 등 다른 역할이 핸들을 놓을 때 무시)
            if (!_isDriving) return;

            // 로컬 XR 인터랙터가 놓은 경우에만 처리
            var origin = args.interactorObject.transform.GetComponentInParent<XROrigin>();
            if (origin == null) return;

            _isDriving     = false;
            _lastMoveInput = 0f;
            _lastTurnInput = 0f;

            SetActionsEnabled(false);
            SetInputRpc(0f, 0f);
            SetLocomotionEnabled(origin, true);

            _cameraSwitcher?.SwitchPlayerView();
            onDriveStopped.Invoke();
        }

        private void OnRoleSyncRoleChanged(RoleSync.StationRole newRole)
        {
            if (newRole == RoleSync.StationRole.Driver || !_isDriving) return;

            _isDriving     = false;
            _lastMoveInput = 0f;
            _lastTurnInput = 0f;

            SetActionsEnabled(false);
            SetInputRpc(0f, 0f);
            if (_cachedOrigin != null) SetLocomotionEnabled(_cachedOrigin, true);

            _cameraSwitcher?.SwitchPlayerView();
            onDriveStopped.Invoke();
        }

        // ─── 헬퍼 ─────────────────────────────────────────────
        private static void SetLocomotionEnabled(XROrigin origin, bool enabled)
        {
            var providers = origin.GetComponentsInChildren<LocomotionProvider>(includeInactive: true);
            foreach (var provider in providers)
                provider.enabled = enabled;
        }

        private void SetActionsEnabled(bool enabled)
        {
            if (_moveInputAction != null && _moveInputAction.action != null)
            {
                if (enabled) _moveInputAction.action.Enable();
                else         _moveInputAction.action.Disable();
            }
        }

        private static Vector2 ReadActionVector2(InputActionReference actionRef)
        {
            if (actionRef == null || actionRef.action == null) return Vector2.zero;

            var action = actionRef.action;
            if (action.expectedControlType == "Vector2")
                return action.ReadValue<Vector2>();

            return new Vector2(0f, action.ReadValue<float>());
        }

        // ─── 네트워크 RPC ─────────────────────────────────────

        /// <summary>
        /// 입력 상태를 서버에 전달한다. 입력이 바뀔 때만 호출된다.
        /// 실제 이동은 서버 Update에서 매 프레임 처리한다.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SetInputRpc(float moveInput, float turnInput, RpcParams rpcParams = default)
        {
            // 서버 검증: Driver 역할 보유자만 허용
            if (RoleSync.Instance != null &&
                RoleSync.Instance.GetOccupant(RoleSync.StationRole.Driver) != rpcParams.Receive.SenderClientId)
                return;

            _serverMoveInput = moveInput;
            _serverTurnInput = turnInput;
        }
    }
}
