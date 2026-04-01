using System.Collections;
using IronSarcophagus.Network;
using IronSarcophagus.Systems;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// Tank 산하 오브젝트에 부착. _tankRoot/_tankBody/_handleInteractable을 참조로 받아 조종 입력을 처리한다.
    ///
    /// 흐름:
    ///   핸들 Grab → CameraSwitcher.SwitchDriverView + 액션 활성화
    ///   입력 변화 시 → SetInputRpc(서버 입력 상태 갱신)
    ///   서버 Update  → 저장된 입력으로 _tankRoot 이동 / _tankBody 회전 및 속도 계산 (NetworkVariable 갱신)
    ///   클라이언트  → NetworkTransform으로 위치 동기화 및 NetworkVariable로 속도/상태값 동기화
    ///   핸들 Release → SetInputRpc(0,0) + CameraSwitcher.SwitchPlayerView
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    public class TankDriver : NetworkBehaviour
    {
        // ─── 참조 ─────────────────────────────────────────────
        [Header("References")]
        [SerializeField] private CameraSwitcher _cameraSwitcher;
        [SerializeField] private Transform _tankRoot;          // 이동 대상
        [SerializeField] private Transform _tankBody;          // 회전 대상 (바디만)
        [SerializeField] private Rigidbody  _rigidbody;        // _tankRoot의 Rigidbody (충돌 이동용)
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

        /// <summary>씬을 넘어 구독 가능한 static 이벤트 (로컬 플레이어 기준).</summary>
        public static event System.Action OnLocalDriveStarted;
        public static event System.Action OnLocalDriveStopped;

        // ─── 내부 상태 ────────────────────────────────────────
        private bool _isDriving;
        private float _lastMoveInput;
        private float _lastTurnInput;
        private XROrigin _cachedOrigin;
        private float _serverCurrentSpeed;   // 서버 전용 속도 (FixedUpdate와 Update 사이 공유)

        // ─── 네트워크 동기화 변수 (서버 -> 클라이언트 전파) ────
        private NetworkVariable<float> _netMoveInput = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private NetworkVariable<float> _netTurnInput = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private NetworkVariable<float> _netCurrentSpeed = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public bool IsDriving => _isDriving;
        
        /// <summary>현재 이동 속도 (m/s). 양수=전진, 음수=후진. DriverHUDController 등에서 폴링용.</summary>
        public float CurrentSpeed => _netCurrentSpeed.Value;
        
        /// <summary>최대 이동 속도 (m/s). 속도 게이지 비율 계산용.</summary>
        public float MaxSpeed => _moveSpeed;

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
            else
                StartCoroutine(WaitForRoleSync());
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            StopAllCoroutines();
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
            // 클라이언트: 로컬 운전자의 입력 변화 감지 및 서버로 전송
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

            // 서버 전용: 속도 계산 및 NetworkVariable 갱신 (실제 이동은 FixedUpdate)
            if (!IsServer) return;

            if (_tankRoot != null && _tankBody != null)
            {
                float targetSpeed = _netMoveInput.Value * _moveSpeed;
                bool isDecelerating = Mathf.Abs(targetSpeed) < Mathf.Abs(_netCurrentSpeed.Value)
                                   || (targetSpeed != 0f && Mathf.Sign(targetSpeed) != Mathf.Sign(_netCurrentSpeed.Value));
                float rate = isDecelerating ? _moveSpeed / _decelTime : _moveSpeed / _accelTime;

                _serverCurrentSpeed = Mathf.MoveTowards(_serverCurrentSpeed, targetSpeed, rate * Time.deltaTime);
                _netCurrentSpeed.Value = _serverCurrentSpeed;
            }
        }

        private void FixedUpdate()
        {
            // 서버 전용: Rigidbody velocity 기반 이동 — 물리엔진이 충돌을 처리합니다.
            if (!IsServer || _tankRoot == null || _tankBody == null) return;

            // 회전 (forward 방향에 영향을 주므로 먼저 처리)
            if (!Mathf.Approximately(_netTurnInput.Value, 0f))
                _tankBody.Rotate(Vector3.up, _netTurnInput.Value * _turnSpeed * Time.fixedDeltaTime, Space.Self);

            if (_rigidbody != null)
            {
                // Y 속도는 유지(중력/경사 처리), X·Z만 이동 방향으로 덮어씁니다.
                Vector3 moveVel = _tankBody.forward * _serverCurrentSpeed;
                _rigidbody.linearVelocity = new Vector3(moveVel.x, _rigidbody.linearVelocity.y, moveVel.z);
            }
            else
            {
#if UNITY_EDITOR
                Debug.LogWarning("[TankDriver] Rigidbody가 연결되지 않았습니다. Inspector에서 연결하세요.");
#endif
                _tankRoot.Translate(_tankBody.forward * (_serverCurrentSpeed * Time.fixedDeltaTime), Space.World);
            }
        }

        // ─── XR 이벤트 ────────────────────────────────────────
        private void OnHandleGrabbed(SelectEnterEventArgs args)
        {
            if (RoleSync.Instance == null || RoleSync.Instance.LocalRole != RoleSync.StationRole.Driver) return;
            
            var origin = args.interactorObject.transform.GetComponentInParent<XROrigin>();
            if (origin == null) return;

            _isDriving = true;
            _cachedOrigin = origin;
            SetActionsEnabled(true);
            SetLocomotionEnabled(origin, false);

            _cameraSwitcher?.SwitchDriverView();
            onDriveStarted.Invoke();
            OnLocalDriveStarted?.Invoke();
        }

        private void OnHandleReleased(SelectExitEventArgs args)
        {
            if (!_isDriving) return;

            var origin = args.interactorObject.transform.GetComponentInParent<XROrigin>();
            if (origin == null) return;

            _isDriving = false;
            _lastMoveInput = 0f;
            _lastTurnInput = 0f;

            SetActionsEnabled(false);
            SetInputRpc(0f, 0f);
            SetLocomotionEnabled(origin, true);

            _cameraSwitcher?.SwitchPlayerView();
            onDriveStopped.Invoke();
            OnLocalDriveStopped?.Invoke();
        }

        private void OnRoleSyncRoleChanged(RoleSync.StationRole newRole)
        {
            if (newRole == RoleSync.StationRole.Driver) return;

            _isDriving = false;
            _lastMoveInput = 0f;
            _lastTurnInput = 0f;

            SetActionsEnabled(false);
            SetInputRpc(0f, 0f);
            if (_cachedOrigin != null) SetLocomotionEnabled(_cachedOrigin, true);

            _cameraSwitcher?.SwitchPlayerView();
            onDriveStopped.Invoke();
            OnLocalDriveStopped?.Invoke();
        }

        private IEnumerator WaitForRoleSync()
        {
            yield return new WaitUntil(() => RoleSync.Instance != null);
            RoleSync.Instance.OnLocalRoleChanged += OnRoleSyncRoleChanged;
        }

        // ─── 헬퍼 ─────────────────────────────────────────────
        private static void SetLocomotionEnabled(XROrigin origin, bool enabled)
        {
            var providers = origin.GetComponentsInChildren<LocomotionProvider>(includeInactive: true);
            foreach (var provider in providers)
            {
                // 씬 정책: 03_Game에서는 ContinuousMoveProvider를 복원하지 않는다
                if (enabled && !XRLocomotionSceneController.IsMoveAllowed
                    && provider is ContinuousMoveProvider)
                    continue;

                provider.enabled = enabled;
            }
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
        /// 클라이언트의 로컬 입력값을 서버로 보냅니다.
        /// 서버는 이를 수신하여 NetworkVariable을 업데이트하고, 이는 다시 모든 클라이언트에게 전파됩니다.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SetInputRpc(float moveInput, float turnInput, RpcParams rpcParams = default)
        {
            if (RoleSync.Instance != null &&
                RoleSync.Instance.GetOccupant(RoleSync.StationRole.Driver) != rpcParams.Receive.SenderClientId)
                return;

            // NetworkVariable 갱신 (서버에서 작성 권한 가짐)
            _netMoveInput.Value = moveInput;
            _netTurnInput.Value = turnInput;
        }
    }
}