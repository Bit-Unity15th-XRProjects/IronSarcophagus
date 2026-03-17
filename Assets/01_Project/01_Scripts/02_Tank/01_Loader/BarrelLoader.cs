// ============================================================
// [유니티 설정 방법]
//
// 1. 포신(Barrel) 오브젝트 또는 약실(Chamber) 위치의 빈 GameObject 선택
//    Inspector > Add Component > BarrelLoader
//    Inspector > Add Component > XRSocketInteractor
//
// 2. XRSocketInteractor 설정
//    - Interaction Layer Mask : AmmoPack이 속한 레이어 (기본 Default 가능)
//    - Socket Active : true
//    - Attach Transform     : 포탄이 정렬될 위치/방향의 빈 자식 GameObject
//    - Show Interactable Hover Meshes : true (삽입 위치 미리보기)
//
// 3. BarrelLoader 컴포넌트 인스펙터 설정
//    - Aim Controller : AimController 컴포넌트 연결 (포수 GameObject)
//    - Socket         : 이 GameObject에 달린 XRSocketInteractor 자동 연결됨
//
// 4. AmmoPack 프리팹 설정 확인
//    - InteractionLayerMask가 소켓과 일치해야 삽입됩니다.
// ============================================================

using Unity.Netcode;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace IronSarcophagus.Tank.Gunner
{
    /// <summary>
    /// 포신 약실 소켓 — AmmoPack 삽입/제거를 감지해 AimController의 장전 상태를 갱신합니다.
    ///
    /// 의존 관계:
    ///   - XRSocketInteractor  → selectEntered / selectExited 이벤트 구독
    ///   - AmmoPack            → NotifyLoaded() / CancelLoad() 호출 (서버에서만)
    ///   - AimController       → IsLoaded 플래그 설정
    /// </summary>
    [RequireComponent(typeof(XRSocketInteractor))]
    public class BarrelLoader : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private AimController aimController;
        [SerializeField] private BallisticCalc ballisticCalc;

        private XRSocketInteractor _socket;
        private AmmoPack _loadedPack;

        private void Awake()
        {
            _socket = GetComponent<XRSocketInteractor>();
            _socket.selectEntered.AddListener(OnAmmoInserted);
            _socket.selectExited.AddListener(OnAmmoRemoved);
        }

        private void OnDestroy()
        {
            if (_socket == null) return;
            _socket.selectEntered.RemoveListener(OnAmmoInserted);
            _socket.selectExited.RemoveListener(OnAmmoRemoved);
        }

        // ─── 삽입 ─────────────────────────────────────────────────
        private void OnAmmoInserted(SelectEnterEventArgs args)
        {
            if (!args.interactableObject.transform.TryGetComponent<AmmoPack>(out var pack))
                return;

            _loadedPack = pack;

            // AmmoPack.NotifyLoaded()는 서버에서만 유효합니다.
            // 클라이언트에서 호출해도 내부에서 IsServer 체크 후 무시합니다.
            pack.NotifyLoaded();

            // AimController는 로컬 판정이므로 모든 클라이언트에서 설정합니다.
            if (aimController != null)
                aimController.IsLoaded = true;

            if (ballisticCalc != null)
                ballisticCalc.SetAmmoData(pack.AmmoData);
        }

        // ─── 제거 ─────────────────────────────────────────────────
        private void OnAmmoRemoved(SelectExitEventArgs args)
        {
            if (_loadedPack == null) return;

            _loadedPack.CancelLoad();
            _loadedPack = null;

            if (aimController != null)
                aimController.IsLoaded = false;
        }

        /// <summary>
        /// FireSystem이 발사 완료 후 호출합니다.
        /// AmmoPack.NotifyFired()를 서버에서 실행하고 소켓을 비웁니다.
        /// </summary>
        public void NotifyFired()
        {
            if (_loadedPack == null) return;

            _loadedPack.NotifyFired(); // 서버에서만 실질 처리됨 (내부 IsServer 체크)
            _loadedPack = null;

            if (aimController != null)
                aimController.IsLoaded = false;
        }
    }
}
