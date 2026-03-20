// ============================================================
// [유니티 설정 방법]
//
// 1. 씬의 적절한 오브젝트에 Add Component > CameraSwitcher
//
// 2. 인스펙터 설정
//    ┌─ References ─────────────────────────────────────────────────┐
//    │  XR Origin        : 씬의 XROrigin (없으면 자동 탐색)         │
//    │  Driver Camera Pos: 조종수 시점 위치 기준 Transform           │
//    │                     (전차 TankRoot 하위 빈 오브젝트 배치)     │
//    │  Avatar Root      : 아바타 루트 Transform                     │
//    │                     TankRoot의 자식으로 배치 권장             │
//    │                     → Rigidbody 있으면 자동으로 isKinematic   │
//    └──────────────────────────────────────────────────────────────┘
//
// 3. 카메라 전환 흐름
//    Player : XR Origin 자유  → HMD가 카메라 위치/회전 제어
//    Driver : XR Origin을 매 프레임 보정 → 카메라 위치를 driverCameraPos에 고정
//             TrackedPoseDriver는 항상 ON → 고개 회전 유지
//             Avatar는 driverCameraPos에 매 프레임 고정 (중력 무시)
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
    /// Driver ↔ Player 카메라 전환을 처리한다.
    ///
    /// TrackedPoseDriver는 항상 ON 상태 유지 (고개 회전 기능 보존).
    /// Driver 뷰 : XR Origin 위치를 매 프레임 보정해 카메라를 driverCameraPos에 고정.
    ///             아바타는 driverCameraPos에 고정, Rigidbody isKinematic 처리.
    /// Player 뷰 : XR Origin을 자유롭게 두어 HMD가 카메라를 제어.
    /// </summary>
    public class CameraSwitcher : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private XROrigin xrOrigin;

        [Tooltip("조종수 시점 위치 기준 Transform (TankRoot 하위 빈 오브젝트)")]
        [SerializeField] private Transform driverCameraPos;
        [SerializeField] private Transform driverSeatPos;

        private bool _isDriving;
        private Quaternion _prevDriverCameraRot;

        private void Awake()
        {
            EnsureReferences();
        }

        private void Start()
        {
            SwitchPlayerView();
        }

        private void LateUpdate()
        {
            if (!_isDriving || driverCameraPos == null || xrOrigin == null || xrOrigin.Camera == null) return;

            // driverCameraPos 회전 델타를 XR Origin에 적용 (전차 회전 반영, 고개 회전 유지).
            Quaternion rotDelta = driverCameraPos.rotation * Quaternion.Inverse(_prevDriverCameraRot);
            xrOrigin.transform.rotation = rotDelta * xrOrigin.transform.rotation;
            _prevDriverCameraRot = driverCameraPos.rotation;

            // XR Origin을 이동해 카메라 world position을 driverCameraPos에 고정.
            Vector3 delta = driverCameraPos.position - xrOrigin.Camera.transform.position;
            xrOrigin.transform.position += delta;
        }

        // ── 공개 메서드 (UnityEvent 연결용) ────────────────────────────
        public void SwitchPlayerView()
        {
            if (!_isDriving) return;
            _isDriving = false;

            EnsureReferences();

            // Grab을 뗐을 때 driverSeatPos 위치로 복귀.
            if (xrOrigin != null && driverSeatPos != null)
            {
                xrOrigin.transform.position = driverSeatPos.position;
                xrOrigin.transform.rotation = driverSeatPos.rotation;
            }
        }

        public void SwitchDriverView()
        {
            if (_isDriving) return;
            _isDriving = true;

            EnsureReferences();

            _prevDriverCameraRot = driverCameraPos.rotation;
        }

        /// <summary>null인 참조를 재탐색합니다.</summary>
        private void EnsureReferences()
        {
            if (xrOrigin == null)
                xrOrigin = FindAnyObjectByType<XROrigin>();

            if (xrOrigin == null) return;
        }
    }
}
