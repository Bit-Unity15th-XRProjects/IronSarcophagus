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
//    핸들을 잡은 손의 Transform을 기준으로 전진/후진, 좌/우 회전을 계산합니다.
//    (핸들 로컬 Z축 = 전진, 핸들 로컬 X축 = 회전)
// ============================================================

using Unity.Netcode;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 조종수 핸들 XR Grab → 전차 이동 입력을 서버로 전달하고 카메라를 전환한다.
    ///
    /// 흐름:
    ///   핸들 Grab → onDriveStarted 이벤트 → CameraSwitcher.SwitchDriverView
    ///   매 Update → 잡은 손 Transform 기반 입력 계산 → MoveRpc(서버 전달)
    ///   핸들 Release → onDriveStopped 이벤트 → CameraSwitcher.SwitchGunnerView
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    [RequireComponent(typeof(UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable))]
    public class DriverController : NetworkBehaviour
    {
        // ─── 참조 ─────────────────────────────────────────────
        [Header("References")]
        [SerializeField] private CameraSwitcher cameraSwitcher;
        [SerializeField] private Transform tankRoot;

        // ─── 설정값 ───────────────────────────────────────────
        [Header("Drive Settings")]
        [SerializeField] private float moveSpeed = 5f;
        [SerializeField] private float turnSpeed = 60f;

        // ─── 이벤트 ──────────────────────────────────────────
        [Header("Events")]
        public UnityEvent onDriveStarted;
        public UnityEvent onDriveStopped;

        // ─── 내부 상태 ────────────────────────────────────────
        private UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable _handleInteractable;
        private Transform _driverHandTransform;   // 핸들을 잡은 손의 Transform
        private bool _isDriving;

        public bool IsDriving => _isDriving;

        // ─── 생애주기 ─────────────────────────────────────────
        private void Awake()
        {
            _handleInteractable = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();

            // 핸들은 고정 오브젝트 — 손을 따라 움직이지 않습니다.
            _handleInteractable.trackPosition = false;
            _handleInteractable.trackRotation = false;
            _handleInteractable.throwOnDetach  = false;

            _handleInteractable.selectEntered.AddListener(OnHandleGrabbed);
            _handleInteractable.selectExited.AddListener(OnHandleReleased);
        }

        private void OnDestroy()
        {
            if (_handleInteractable == null) return;
            _handleInteractable.selectEntered.RemoveListener(OnHandleGrabbed);
            _handleInteractable.selectExited.RemoveListener(OnHandleReleased);
        }

        private void Update()
        {
            if (!_isDriving || _driverHandTransform == null) return;

            // 핸들을 잡은 손의 로컬 오프셋으로 이동/회전 입력을 계산합니다.
            // Z 오프셋 → 전진/후진,  X 오프셋 → 좌/우 회전
            Vector3 localOffset = transform.InverseTransformPoint(_driverHandTransform.position);
            float moveInput = Mathf.Clamp(localOffset.z, -1f, 1f);
            float turnInput = Mathf.Clamp(localOffset.x, -1f, 1f);

            MoveRpc(moveInput, turnInput);
        }

        // ─── XR 이벤트 ────────────────────────────────────────
        private void OnHandleGrabbed(SelectEnterEventArgs args)
        {
            _isDriving            = true;
            _driverHandTransform  = args.interactorObject.transform;

            // 카메라 전환 (로컬 클라이언트만)
            cameraSwitcher?.SwitchDriverView();
            onDriveStarted.Invoke();
        }

        private void OnHandleReleased(SelectExitEventArgs args)
        {
            _isDriving           = false;
            _driverHandTransform = null;

            // 이동 정지 신호를 서버에 전달합니다.
            MoveRpc(0f, 0f);

            cameraSwitcher?.SwitchPlayerView();
            onDriveStopped.Invoke();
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
