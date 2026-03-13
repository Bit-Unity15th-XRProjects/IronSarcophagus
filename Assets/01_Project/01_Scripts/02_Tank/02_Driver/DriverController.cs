// ============================================================
// [유니티 설정 방법]
//
// 1. 조종수 핸들 오브젝트에 Add Component > DriverController
//    → NetworkObject, XRGrabInteractable이 자동으로 함께 추가됩니다.
//
// 2. 인스펙터 설정
//    ┌─ References ─────────────────────────────────────────┐
//    │  Camera Switcher : 씬의 CameraSwitcher 컴포넌트      │
//    │  Tank Root       : 전차 루트 오브젝트 Transform      │
//    │                    (이동/회전의 기준)                 │
//    └──────────────────────────────────────────────────────┘
//    ┌─ Input Actions ──────────────────────────────────────┐
//    │  Move Action : float 또는 Vector2(y축) 액션          │
//    │                (예: XRI LeftHand/Primary2DAxis y)    │
//    │  Turn Action : float 또는 Vector2(x축) 액션          │
//    │                (예: XRI LeftHand/Primary2DAxis x)    │
//    └──────────────────────────────────────────────────────┘
//    ┌─ Drive Settings ─────────────────────────────────────┐
//    │  Move Speed   : 전차 이동 속도 (m/s)                 │
//    │  Turn Speed   : 전차 회전 속도 (deg/s)               │
//    └──────────────────────────────────────────────────────┘
//    ┌─ Events (선택) ──────────────────────────────────────┤
//    │  On Drive Started : 핸들 잡을 때 (카메라 전환 연결)  │
//    │  On Drive Stopped : 핸들 놓을 때 (카메라 복귀 연결)  │
//    └──────────────────────────────────────────────────────┘
//
// 3. CameraSwitcher 이벤트 연결 (Inspector)
//    On Drive Started → CameraSwitcher.SwitchDriverView
//    On Drive Stopped → CameraSwitcher.SwitchGunnerView
//
// 4. XR 핸들 오브젝트는 전차 내부 고정 위치에 배치합니다.
//    XRGrabInteractable > Movement Type : Instantaneous 권장
//    trackPosition / trackRotation / throwOnDetach : Awake에서 자동 false 처리
//
// 5. 입력 축
//    Move Action → 전진(+1) / 후진(-1)
//    Turn Action → 우회전(+1) / 좌회전(-1)
//    핸들을 잡은 동안에만 액션이 활성화됩니다.
// ============================================================

using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 조종수 핸들 XR Grab → InputActionReference 입력을 서버로 전달하고 카메라를 전환한다.
    ///
    /// 흐름:
    ///   핸들 Grab → onDriveStarted 이벤트 → CameraSwitcher.SwitchDriverView + 액션 활성화
    ///   매 Update → InputActionReference 값 읽기 → MoveRpc(서버 전달)
    ///   핸들 Release → onDriveStopped 이벤트 → CameraSwitcher.SwitchGunnerView + 액션 비활성화
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    [RequireComponent(typeof(XRGrabInteractable))]
    public class DriverController : NetworkBehaviour
    {
        // ─── 참조 ─────────────────────────────────────────────
        [Header("References")]
        [SerializeField] private CameraSwitcher cameraSwitcher;
        [SerializeField] private Transform tankRoot;

        // ─── 입력 액션 ────────────────────────────────────────
        [Header("Input Actions")]
        [Tooltip("전진/후진 입력 (float). 예: Primary2DAxis/y, Trigger 등")]
        [SerializeField] private InputActionReference moveAction;
        [Tooltip("좌/우 회전 입력 (float). 예: Primary2DAxis/x 등")]
        [SerializeField] private InputActionReference turnAction;

        // ─── 설정값 ───────────────────────────────────────────
        [Header("Drive Settings")]
        [SerializeField] private float moveSpeed = 5f;
        [SerializeField] private float turnSpeed = 60f;
        [SerializeField, Range(0f, 0.3f)] private float inputDeadzone = 0.08f;

        // ─── 이벤트 ──────────────────────────────────────────
        [Header("Events")]
        public UnityEvent onDriveStarted;
        public UnityEvent onDriveStopped;

        // ─── 내부 상태 ────────────────────────────────────────
        private XRGrabInteractable _handleInteractable;
        private bool _isDriving;
        private float _lastMoveInput;
        private float _lastTurnInput;

        public bool IsDriving => _isDriving;

        // ─── 생애주기 ─────────────────────────────────────────
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            _handleInteractable = GetComponent<XRGrabInteractable>();

            // 핸들은 고정 오브젝트 — 손을 따라 움직이지 않습니다.
            _handleInteractable.trackPosition = false;
            _handleInteractable.trackRotation = false;
            _handleInteractable.throwOnDetach  = false;

            _handleInteractable.selectEntered.AddListener(OnHandleGrabbed);
            _handleInteractable.selectExited.AddListener(OnHandleReleased);
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            if (_handleInteractable != null)
            {
                _handleInteractable.selectEntered.RemoveListener(OnHandleGrabbed);
                _handleInteractable.selectExited.RemoveListener(OnHandleReleased);
            }

            SetActionsEnabled(false);
        }

        private void Update()
        {
            if (!_isDriving) return;

            float rawMove = ReadActionFloat(moveAction);
            float rawTurn = ReadActionFloat(turnAction);

            float moveInput = Mathf.Abs(rawMove) > inputDeadzone ? Mathf.Clamp(rawMove, -1f, 1f) : 0f;
            float turnInput = Mathf.Abs(rawTurn) > inputDeadzone ? Mathf.Clamp(rawTurn, -1f, 1f) : 0f;

            // 입력 변화가 없으면 RPC를 보내지 않아 불필요한 네트워크 트래픽을 줄입니다.
            if (Mathf.Approximately(moveInput, _lastMoveInput) &&
                Mathf.Approximately(turnInput, _lastTurnInput)) return;

            _lastMoveInput = moveInput;
            _lastTurnInput = turnInput;
            MoveRpc(moveInput, turnInput);
        }

        // ─── XR 이벤트 ────────────────────────────────────────
        private void OnHandleGrabbed(SelectEnterEventArgs args)
        {
            // 로컬 XR 인터랙터가 잡은 경우에만 처리 (네트워크 전파 방어)
            if (!args.interactorObject.transform.GetComponentInParent<XROrigin>()) return;

            _isDriving = true;
            SetActionsEnabled(true);

            cameraSwitcher?.SwitchDriverView();
            onDriveStarted.Invoke();
        }

        private void OnHandleReleased(SelectExitEventArgs args)
        {
            // 로컬 XR 인터랙터가 놓은 경우에만 처리
            if (!args.interactorObject.transform.GetComponentInParent<XROrigin>()) return;

            _isDriving     = false;
            _lastMoveInput = 0f;
            _lastTurnInput = 0f;

            SetActionsEnabled(false);
            MoveRpc(0f, 0f);

            cameraSwitcher?.SwitchPlayerView();
            onDriveStopped.Invoke();
        }

        // ─── 헬퍼 ─────────────────────────────────────────────
        private void SetActionsEnabled(bool enabled)
        {
            if (moveAction != null && moveAction.action != null)
            {
                if (enabled) moveAction.action.Enable();
                else         moveAction.action.Disable();
            }

            if (turnAction != null && turnAction.action != null)
            {
                if (enabled) turnAction.action.Enable();
                else         turnAction.action.Disable();
            }
        }

        /// <summary>
        /// float 또는 Vector2 액션에서 1D 값을 읽어 반환합니다.
        /// Vector2인 경우 y 채널을 사용합니다.
        /// </summary>
        private static float ReadActionFloat(InputActionReference actionRef)
        {
            if (actionRef == null || actionRef.action == null) return 0f;

            var action = actionRef.action;
            if (action.expectedControlType == "Vector2")
                return action.ReadValue<Vector2>().y;

            return action.ReadValue<float>();
        }

        // ─── 네트워크 RPC ─────────────────────────────────────

        /// <summary>
        /// 이동/회전 입력을 서버에 전달한다.
        /// 서버에서 실제 전차 이동을 처리한다.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void MoveRpc(float moveInput, float turnInput)
        {
            if (tankRoot == null) return;

            // 서버에서 전차 루트 Transform을 직접 조작합니다.
            // 이후 NetworkTransform이 클라이언트에 위치를 자동 동기화합니다.
            tankRoot.Translate(Vector3.forward * (moveInput * moveSpeed * Time.deltaTime), Space.Self);
            tankRoot.Rotate(Vector3.up, turnInput * turnSpeed * Time.deltaTime, Space.Self);
        }
    }
}
