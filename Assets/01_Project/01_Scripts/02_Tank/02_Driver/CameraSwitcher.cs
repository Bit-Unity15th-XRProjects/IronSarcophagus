// ============================================================
// [유니티 설정 방법]
//
// 1. 씬의 Player 오브젝트(또는 Tank 루트)에 Add Component > CameraSwitcher
//
// 2. 인스펙터 설정
//    ┌─ Virtual Cameras ────────────────────────────────────┐
//    │  Gunner Camera : 포수석 Cinemachine Camera 오브젝트  │
//    │  Driver Camera : 조종수석 Cinemachine Camera 오브젝트│
//    └──────────────────────────────────────────────────────┘
//    ※ Player 뷰는 Main Camera(XR 헤드 트래킹) 자체를 사용합니다.
//      별도의 PlayerVCam 불필요 — 모든 VCam 비활성화 시 자동 복귀합니다.
//
// 3. 카메라 우선순위 흐름
//    기본      : 모든 VCam Inactive → XR 헤드 트래킹(Main Camera) 제어
//    포수 진입 : Gunner  (Active)  / Driver (Inactive)
//    조종 진입 : Driver  (Active)  / Gunner (Inactive)
//    역할 해제 : 모든 VCam Inactive → XR 헤드 트래킹 복귀
//
// 4. 이벤트 연결 예시 (Inspector UnityEvent)
//    DriverController.onDriveStarted → CameraSwitcher.SwitchDriverView
//    DriverController.onDriveStopped → CameraSwitcher.SwitchPlayerView
//
// 5. Cinemachine Brain
//    메인 카메라(Camera)에 CinemachineBrain 컴포넌트가 있어야 합니다.
// ============================================================

using Unity.Cinemachine;
using UnityEngine;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// Player ↔ Gunner ↔ Driver 카메라를 Cinemachine Priority로 전환한다.
    /// 카메라 전환은 로컬 클라이언트에서만 동작한다.
    /// </summary>
    public class CameraSwitcher : MonoBehaviour
    {
        [Header("Virtual Cameras")]
        [SerializeField] private CinemachineCamera gunnerCamera;
        [SerializeField] private CinemachineCamera driverCamera;

        // Priority 값 : 높은 쪽이 CinemachineBrain에 의해 활성 카메라로 선택됩니다.
        private const int ActivePriority   = 10;
        private const int InactivePriority = -10;

        private void Start()
        {
            SwitchPlayerView();
        }

        /// <summary>
        /// 기본 플레이어 뷰로 복귀합니다.
        /// 모든 VCam을 비활성화하면 CinemachineBrain이 제어권을 놓고
        /// XR 헤드 트래킹(Main Camera)이 자동으로 복귀합니다.
        /// </summary>
        public void SwitchPlayerView()
        {
            SetPriority(gunnerCamera, InactivePriority);
            SetPriority(driverCamera, InactivePriority);
        }

        /// <summary>포수석 카메라로 전환합니다.</summary>
        public void SwitchGunnerView()
        {
            SetPriority(gunnerCamera, ActivePriority);
            SetPriority(driverCamera, InactivePriority);
        }

        /// <summary>조종수석 카메라로 전환합니다.</summary>
        public void SwitchDriverView()
        {
            SetPriority(driverCamera, ActivePriority);
            SetPriority(gunnerCamera, InactivePriority);
        }

        private void SetPriority(CinemachineCamera cam, int priority)
        {
            if (cam == null) return;
            cam.Priority = priority;
        }
    }
}
