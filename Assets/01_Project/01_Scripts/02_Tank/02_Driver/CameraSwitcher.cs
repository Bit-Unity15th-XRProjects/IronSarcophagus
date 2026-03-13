// ============================================================
// [유니티 설정 방법]
//
// 1. Player 오브젝트(또는 Tank 루트)에 Add Component > CameraSwitcher
//
// 2. 인스펙터 설정 (비워두면 Awake에서 자동 탐색)
//    ┌─ Virtual Cameras ────────────────────────────────────┐
//    │  Gunner Camera : 포수석 CinemachineCamera 오브젝트   │
//    │  Driver Camera : 조종수석 CinemachineCamera 오브젝트 │
//    ├─ References ─────────────────────────────────────────┤
//    │  Brain         : Main Camera의 CinemachineBrain      │
//    │  XR Origin     : 씬의 XROrigin (없으면 자동 탐색)   │
//    └──────────────────────────────────────────────────────┘
//
// 3. 카메라 전환 흐름
//    Player  : TrackedPoseDriver ON  / Brain OFF / 모든 VCam disabled
//    Gunner  : TrackedPoseDriver OFF / Brain ON  / gunnerCamera enabled
//    Driver  : TrackedPoseDriver OFF / Brain ON  / driverCamera enabled
//
// ※ 핵심: camera.enabled 가 아닌 TrackedPoseDriver.enabled 를 끄는 것이 중요합니다.
//    camera.enabled = false 는 렌더링만 끄고, TrackedPoseDriver는 계속 카메라
//    Transform을 HMD 위치로 덮어씁니다. 이 충돌이 화면 진동의 원인입니다.
//
// 4. 이벤트 연결 예시
//    DriverController.onDriveStarted  → CameraSwitcher.SwitchDriverView
//    DriverController.onDriveStopped  → CameraSwitcher.SwitchPlayerView
//    CameraSwitcher.OnViewChanged     → 다른 시스템에서 상태 구독 가능
// ============================================================

using System;
using Unity.Cinemachine;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem.XR;

namespace IronSarcophagus.Tank
{
    public enum CameraView { None = -1, Player, Gunner, Driver }

    /// <summary>
    /// Player ↔ Gunner ↔ Driver 카메라를 CinemachineCamera.enabled로 전환한다.
    /// XR 트래킹은 Camera.enabled가 아닌 TrackedPoseDriver.enabled로 제어한다.
    /// </summary>
    public class CameraSwitcher : MonoBehaviour
    {
        [Header("Virtual Cameras")]
        [SerializeField] private CinemachineCamera gunnerCamera;
        [SerializeField] private CinemachineCamera driverCamera;

        [Header("References")]
        [SerializeField] private CinemachineBrain brain;
        [SerializeField] private XROrigin xrOrigin;

        /// <summary>현재 활성 카메라 뷰.</summary>
        public CameraView CurrentView { get; private set; } = CameraView.None;

        /// <summary>카메라 뷰가 변경될 때 발생합니다.</summary>
        public event Action<CameraView> OnViewChanged;

        private TrackedPoseDriver _trackedPoseDriver;

        private void Awake()
        {
            EnsureReferences();
        }

        /// <summary>
        /// null인 참조를 재탐색합니다.
        /// Awake 시점에 XROrigin이 아직 스폰되지 않은 경우(멀티플레이)를 대비해
        /// SwitchView 호출 시에도 실행합니다.
        /// </summary>
        private void EnsureReferences()
        {
            if (brain == null)
                brain = Camera.main != null ? Camera.main.GetComponent<CinemachineBrain>() : null;

            if (_trackedPoseDriver == null)
            {
                if (xrOrigin == null)
                    xrOrigin = FindAnyObjectByType<XROrigin>();

                if (xrOrigin != null && xrOrigin.Camera != null)
                    _trackedPoseDriver = xrOrigin.Camera.GetComponent<TrackedPoseDriver>();
            }
        }

        private void Start()
        {
            SwitchView(CameraView.Player);
        }

        // ── 공개 단축 메서드 (UnityEvent 연결용) ───────────────────────
        public void SwitchPlayerView() => SwitchView(CameraView.Player);
        public void SwitchGunnerView()  => SwitchView(CameraView.Gunner);
        public void SwitchDriverView()  => SwitchView(CameraView.Driver);

        /// <summary>카메라 뷰를 전환합니다. 동일 뷰 중복 호출은 무시됩니다.</summary>
        public void SwitchView(CameraView view)
        {
            if (CurrentView == view) return;

            // Awake 시 못 찾은 참조를 재시도 (멀티플레이 스폰 타이밍 대응)
            EnsureReferences();

            CurrentView = view;
            bool isTankView = view != CameraView.Player;

            // XR TrackedPoseDriver: 탱크 뷰에서 OFF → CinemachineBrain과 충돌 방지
            if (_trackedPoseDriver != null)
                _trackedPoseDriver.enabled = !isTankView;

            // CinemachineBrain: 탱크 뷰일 때만 활성화
            if (brain != null)
                brain.enabled = isTankView;

            // 각 VCam은 해당 뷰일 때만 활성화
            SetCameraEnabled(gunnerCamera, view == CameraView.Gunner);
            SetCameraEnabled(driverCamera, view == CameraView.Driver);

            OnViewChanged?.Invoke(view);
        }

        private static void SetCameraEnabled(CinemachineCamera cam, bool active)
        {
            if (cam != null) cam.enabled = active;
        }
    }
}
