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
//   3. 탐색 성공 → HUD를 XR Origin 자식으로 부착
//      - SharedHUD : 즉시 활성화
//      - DriverHUD : 부착 후 DriverHUDController.Start()가 비활성화
//                   → TankDriver.onDriveStarted → Show() 시점에 활성화
// ============================================================

using System.Collections;
using IronSarcophagus.Network;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace IronSarcophagus.UI
{
    /// <summary>
    /// 로컬 플레이어의 XR Origin이 씬에 존재하면
    /// SharedHUD·DriverHUD 캔버스를 그 자식으로 동적 부착한다.
    ///
    /// 의존 관계:
    ///   - NetworkManager (멀티 환경)
    ///   - XROrigin (Unity.XR.CoreUtils)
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

            // HUD 부착
            Attach(_sharedHUDRoot, xrOrigin.transform);
            Attach(_driverHUDRoot,  xrOrigin.transform);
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

#if UNITY_EDITOR
            // 에디터 단독 테스트: 씬 내 아무 XROrigin
            return FindAnyObjectByType<XROrigin>();
#else
            return null;
#endif
        }

        // ─── 부착 ─────────────────────────────────────────────────
        private void Attach(GameObject hud, Transform parent)
        {
            if (hud == null) return;

            hud.transform.SetParent(parent, false); // 로컬 포지션 유지
            hud.SetActive(true);
            // DriverHUD는 DriverHUDController.Start()가 즉시 SetActive(false) 처리
        }

        private static void SetActive(GameObject go, bool value)
        {
            if (go != null) go.SetActive(value);
        }
    }
}
