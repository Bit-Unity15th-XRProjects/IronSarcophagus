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
//    Driver : XR Origin을 매 프레임 보정 → 카메라 위치를 _driverCameraPos에 고정
//             TrackedPoseDriver는 항상 ON → 고개 회전 유지
//             Avatar는 _driverCameraPos에 매 프레임 고정 (중력 무시)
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
    /// Driver 뷰 : XR Origin 위치를 매 프레임 보정해 카메라를 _driverCameraPos에 고정.
    ///             아바타는 _driverCameraPos에 고정, Rigidbody isKinematic 처리.
    /// Player 뷰 : XR Origin을 자유롭게 두어 HMD가 카메라를 제어.
    /// </summary>
    public class CameraSwitcher : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private XROrigin _xrOrigin;

        [Tooltip("조종수 시점 위치 기준 Transform (TankRoot 하위 빈 오브젝트)")]
        [SerializeField] private Transform _driverCameraPos;
        [SerializeField] private Transform _driverSeatPos;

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
            if (!_isDriving || _driverCameraPos == null || _xrOrigin == null || _xrOrigin.Camera == null) return;

            // 전차 회전 중 Yaw(수평 회전)만 XR Origin에 반영.
            // Pitch/Roll까지 적용하면 XR Origin에 기울기가 누적되어 뒤틀림이 발생한다.
            float prevYaw = _prevDriverCameraRot.eulerAngles.y;
            float currYaw = _driverCameraPos.rotation.eulerAngles.y;
            float yawDelta = Mathf.DeltaAngle(prevYaw, currYaw);

            if (Mathf.Abs(yawDelta) > 0.001f)
                _xrOrigin.transform.RotateAround(
                    _xrOrigin.Camera.transform.position, Vector3.up, yawDelta);

            _prevDriverCameraRot = _driverCameraPos.rotation;

            // XR Origin을 이동해 카메라 world position을 _driverCameraPos에 고정.
            Vector3 delta = _driverCameraPos.position - _xrOrigin.Camera.transform.position;
            _xrOrigin.transform.position += delta;
        }

        // ── 공개 메서드 (UnityEvent 연결용) ────────────────────────────
        public void SwitchPlayerView()
        {
            if (!_isDriving) return;
            _isDriving = false;

            EnsureReferences();

            // XR Origin에 누적된 pitch/roll 제거 (yaw만 보존)
            ClearOriginTilt();

            _xrOrigin.MoveCameraToWorldLocation(_driverSeatPos.position);
            _xrOrigin.MatchOriginUpCameraForward(Vector3.up, _driverSeatPos.forward);
        }

        public void SwitchDriverView()
        {
            if (_isDriving) return;
            _isDriving = true;

            EnsureReferences();

            ClearOriginTilt();

            _xrOrigin.MoveCameraToWorldLocation(_driverCameraPos.position);
            _xrOrigin.MatchOriginUpCameraForward(Vector3.up, _driverCameraPos.forward);
            _prevDriverCameraRot = _driverCameraPos.rotation; // 첫 LateUpdate 델타가 0이 되도록 초기화
        }

        /// <summary>XR Origin의 pitch/roll을 0으로 리셋하여 뒤틀림을 방지한다.</summary>
        private void ClearOriginTilt()
        {
            if (_xrOrigin == null) return;
            Vector3 euler = _xrOrigin.transform.eulerAngles;
            _xrOrigin.transform.rotation = Quaternion.Euler(0f, euler.y, 0f);
        }

        /// <summary>null인 참조를 재탐색합니다.</summary>
        private void EnsureReferences()
        {
            if (_xrOrigin == null)
                _xrOrigin = FindAnyObjectByType<XROrigin>();

            if (_xrOrigin == null) return;
        }
    }
}
