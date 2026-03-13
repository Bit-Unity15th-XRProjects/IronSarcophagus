// ============================================================
// [유니티 설정 방법]
//
// 1. 씬의 적절한 오브젝트에 Add Component > CameraSwitcher
//
// 2. 인스펙터 설정
//    ┌─ References ─────────────────────────────────────────┐
//    │  XR Origin        : 씬의 XROrigin (없으면 자동 탐색) │
//    │  Driver Camera Pos: 조종수 시점 위치/회전 기준        │
//    │                     Transform (빈 오브젝트를 전차     │
//    │                     조종수 좌석에 배치하고 각도 세팅) │
//    └──────────────────────────────────────────────────────┘
//
// 3. 카메라 전환 흐름
//    Player : TrackedPoseDriver ON  → HMD가 카메라를 제어
//    Driver : TrackedPoseDriver OFF → 카메라를 driverCameraPos 위치/회전으로 고정
//
// 4. 이벤트 연결 예시 (Inspector)
//    DriverController.onDriveStarted → CameraSwitcher.SwitchDriverView
//    DriverController.onDriveStopped → CameraSwitcher.SwitchPlayerView
// ============================================================

using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem.XR;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// TrackedPoseDriver를 껐다 켜서 Driver ↔ Player 카메라 전환을 처리한다.
    ///
    /// Driver 뷰 : TrackedPoseDriver OFF → 카메라를 driverCameraPos 위치/회전으로 고정
    /// Player 뷰 : TrackedPoseDriver ON  → HMD가 다시 카메라를 제어
    /// </summary>
    public class CameraSwitcher : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private XROrigin xrOrigin;
        [Tooltip("조종수 시점 위치/회전을 나타내는 빈 Transform (전차 조종수 좌석에 배치)")]
        [SerializeField] private Transform driverCameraPos;

        private TrackedPoseDriver _trackedPoseDriver;
        private bool _isDriving;

        private void Awake()
        {
            EnsureReferences();
        }

        private void Start()
        {
            SwitchPlayerView();
        }

        // CameraFloorOffset 등이 매 프레임 카메라를 밀어내므로
        // LateUpdate에서 덮어써 위치/회전을 고정한다.
        private void LateUpdate()
        {
            if (!_isDriving || driverCameraPos == null || xrOrigin == null || xrOrigin.Camera == null) return;

            xrOrigin.Camera.transform.SetPositionAndRotation(
                driverCameraPos.position,
                driverCameraPos.rotation);
        }

        // ── 공개 메서드 (UnityEvent 연결용) ────────────────────────────
        public void SwitchPlayerView()
        {
            if (!_isDriving) return;
            _isDriving = false;

            EnsureReferences();

            if (_trackedPoseDriver != null)
                _trackedPoseDriver.enabled = true;
        }

        public void SwitchDriverView()
        {
            if (_isDriving) return;
            _isDriving = true;

            EnsureReferences();

            if (_trackedPoseDriver != null)
                _trackedPoseDriver.enabled = false;
        }

        /// <summary>null인 참조를 재탐색합니다.</summary>
        private void EnsureReferences()
        {
            if (xrOrigin == null)
                xrOrigin = FindAnyObjectByType<XROrigin>();

            if (xrOrigin == null) return;

            if (_trackedPoseDriver == null && xrOrigin.Camera != null)
                _trackedPoseDriver = xrOrigin.Camera.GetComponent<TrackedPoseDriver>();
        }
    }
}
