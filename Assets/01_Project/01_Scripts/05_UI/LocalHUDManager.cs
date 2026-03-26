// ============================================================
// LocalHUDManager — 로컬 플레이어 HUD 동적 부착
//
// [씬 셋업]
// 1. Game 씬 빈 GameObject에 이 컴포넌트를 추가한다.
//
// 2. Inspector 연결
//    ┌─ HUD 루트 ──────────────────────────────────────────┐
//    │  Shared HUD Root : Canvas - SharedHUD GameObject   │
//    │  Driver HUD Root : Canvas - DriverHUD GameObject   │
//    └────────────────────────────────────────────────────┘
//
// [동작 흐름]
//   1. NetworkManager 준비 대기
//   2. 로컬 플레이어의 XR Origin 탐색
//      - LocalClient.PlayerObject 내부 우선
//      - NetworkObject.IsOwner인 XROrigin 차선
//      - 에디터 단독 테스트 시 씬 내 아무 XROrigin
//   3. 탐색 성공 → XR Camera Transform을 HUDFollower에 전달
//      - SharedHUD : 즉시 활성화 후 카메라 앞 플로팅
//      - DriverHUD : 부착 후 DriverHUDController.Start()가 비활성화
//                   → TankDriver.onDriveStarted → Show() 시점에 활성화
//
// [Canvas 설정]
//   SharedHUD / DriverHUD Canvas Render Mode → World Space
//   HUDFollower 컴포넌트를 Canvas 루트에 추가
// ============================================================

using System.Collections;
using IronSarcophagus.Network;
using IronSarcophagus.Tank;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;

namespace IronSarcophagus.UI
{
    /// <summary>
    /// 로컬 플레이어의 XR Origin이 씬에 존재하면
    /// SharedHUD·DriverHUD의 HUDFollower에 XR Camera Transform을 전달한다.
    ///
    /// 의존 관계:
    ///   - NetworkManager (멀티 환경)
    ///   - XROrigin (Unity.XR.CoreUtils)
    ///   - HUDFollower (SharedHUD·DriverHUD Canvas 루트에 필수)
    /// </summary>
    public class LocalHUDManager : MonoBehaviour
    {
        // ─── Inspector ───────────────────────────────────────────
        [Header("HUD 루트")]
        [Tooltip("공용 HUD 캔버스 루트 오브젝트 (Canvas - SharedHUD)")]
        [SerializeField] private GameObject _sharedHUDRoot;
        [Tooltip("운전수 HUD 캔버스 루트 오브젝트 (Canvas - DriverHUD)")]
        [SerializeField] private GameObject _driverHUDRoot;

        [Header("탐색 설정")]
        [Tooltip("XR Origin 탐색 재시도 간격 (초)")]
        [SerializeField] private float _searchInterval = 0.2f;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void Start()
        {
            // 부착 전까지 숨김
            SetActive(_sharedHUDRoot, false);
            SetActive(_driverHUDRoot,  false);

            StartCoroutine(AttachRoutine());
        }

        // ─── 부착 코루틴 ──────────────────────────────────────────
        private IEnumerator AttachRoutine()
        {
            // NetworkManager 준비 대기
            while (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening)
                yield return null;

            // 로컬 XR Origin 탐색
            XROrigin xrOrigin = null;
            while (xrOrigin == null)
            {
                xrOrigin = FindLocalXROrigin();
                if (xrOrigin == null)
                    yield return new WaitForSeconds(_searchInterval);
            }

            // XR Camera Transform 획득 (없으면 XR Origin 루트 사용)
            Transform cameraTf = xrOrigin.Camera != null
                ? xrOrigin.Camera.transform
                : xrOrigin.transform;

            // HUD 플로팅 설정
            Attach(_sharedHUDRoot, cameraTf);
            Attach(_driverHUDRoot,  cameraTf);
        }

        // ─── 탐색 ─────────────────────────────────────────────────
        private XROrigin FindLocalXROrigin()
        {
            // 1순위: LocalClient.PlayerObject 내부 탐색
            var localPlayer = NetworkManager.Singleton.LocalClient?.PlayerObject;
            if (localPlayer != null)
            {
                var xr = localPlayer.GetComponentInChildren<XROrigin>(true);
                if (xr != null) return xr;
            }

            // 2순위: 씬 내 XROrigin 중 NetworkObject.IsOwner인 것
            foreach (var xr in FindObjectsByType<XROrigin>(FindObjectsSortMode.None))
            {
                var netObj = xr.GetComponentInParent<NetworkObject>();
                if (netObj != null && netObj.IsOwner)
                    return xr;
            }

            // 폴백: 씬 내 아무 XROrigin (클라이언트 1인당 XROrigin은 하나뿐이므로 안전)
            return FindAnyObjectByType<XROrigin>();
        }

        // ─── 부착 ─────────────────────────────────────────────────

        /// <summary>
        /// HUD를 활성화하고 HUDFollower에 카메라 Transform을 전달한다.
        /// Canvas는 World Space이므로 SetParent 없이 플로팅으로 동작한다.
        /// </summary>
        private void Attach(GameObject hud, Transform cameraTf)
        {
            if (hud == null) return;

            // GraphicRaycaster 제거 — HUD 전용 Canvas는 버튼 없음, XR 레이캐스트 차단 방지
            var raycaster = hud.GetComponent<GraphicRaycaster>();
            if (raycaster != null)
                Destroy(raycaster);

            // HUDFollower에 카메라 전달 → 초기 위치 즉시 배치 후 매 프레임 추적
            var follower = hud.GetComponent<HUDFollower>();
            if (follower != null)
                follower.SetCamera(cameraTf);
            else
                Debug.LogWarning($"[LocalHUDManager] {hud.name}에 HUDFollower 컴포넌트가 없습니다.");

            // CompassController에 카메라 전달 (DriverHUD 내 나침반 방위 기준)
            var compass = hud.GetComponentInChildren<CompassController>(true);
            if (compass != null)
                compass.SetCamera(cameraTf);

            hud.SetActive(true);
            // DriverHUD는 DriverHUDController.Start()가 즉시 SetActive(false) 처리
        }

        private static void SetActive(GameObject go, bool value)
        {
            if (go != null) go.SetActive(value);
        }
    }
}
