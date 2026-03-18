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

using System;
using IronSarcophagus.Core;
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

        // ─── HUD 구독용 이벤트 ────────────────────────────────────
        // GunnerHUD 등은 AmmoPack 대신 BarrelLoader 이벤트만 구독하면 됩니다.
        // AmmoPack은 교체/소진될 수 있지만 BarrelLoader는 항상 고정된 참조입니다.

        /// <summary>새 탄 박스가 삽입됐을 때. (ammoData, currentRounds, totalRounds)</summary>
        public event Action<AmmoData, int, int> OnAmmoLoaded;

        /// <summary>탄 박스가 제거/소진됐을 때.</summary>
        public event Action OnAmmoUnloaded;

        /// <summary>1발 발사 후 잔탄이 갱신됐을 때. (currentRounds, totalRounds)</summary>
        public event Action<int, int> OnRoundFired;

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

            // 잔탄 변경 이벤트 구독 — HUD로 중계합니다.
            pack.OnRoundsChanged += OnPackRoundsChanged;
            OnAmmoLoaded?.Invoke(pack.AmmoData, pack.CurrentRounds, pack.TotalRounds);
        }

        // ─── 제거 ─────────────────────────────────────────────────
        private void OnAmmoRemoved(SelectExitEventArgs args)
        {
            if (_loadedPack == null) return;

            _loadedPack.OnRoundsChanged -= OnPackRoundsChanged;
            _loadedPack.CancelLoad();
            _loadedPack = null;

            if (aimController != null)
                aimController.IsLoaded = false;

            if (ballisticCalc != null)
                ballisticCalc.SetAmmoData(null);

            OnAmmoUnloaded?.Invoke();
        }

        private void OnPackRoundsChanged(int current, int total)
        {
            OnRoundFired?.Invoke(current, total);
        }

        /// <summary>
        /// FireSystem이 발사 완료 후 호출합니다.
        /// 잔탄을 1 감소시킵니다. 소진 시 AmmoPack이 자체 Despawn → OnAmmoRemoved에서 자동 정리됩니다.
        /// </summary>
        public void NotifyFired()
        {
            if (_loadedPack == null) return;
            _loadedPack.NotifyFired(); // 서버에서만 실질 처리됨 (내부 IsServer 체크)
            // _loadedPack은 유지 — 잔탄이 남아 있으면 계속 장전 상태
        }

#if UNITY_EDITOR
        // ─── 에디터 디버그 ────────────────────────────────────────
        // 1·2·3 키로 미리 등록한 탄종을 즉시 장전합니다.
        // AmmoPack 없이 BallisticCalc / AimController / HUD 이벤트를 직접 구동합니다.

        [Header("Debug (Editor Only)")]
        [SerializeField] private AmmoData _debugAmmo1;
        [SerializeField] private AmmoData _debugAmmo2;
        [SerializeField] private AmmoData _debugAmmo3;

        private void Update()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            if (kb.digit1Key.wasPressedThisFrame) DebugLoadAmmo(_debugAmmo1);
            if (kb.digit2Key.wasPressedThisFrame) DebugLoadAmmo(_debugAmmo2);
            if (kb.digit3Key.wasPressedThisFrame) DebugLoadAmmo(_debugAmmo3);
        }

        private void DebugLoadAmmo(AmmoData data)
        {
            if (data == null)
            {
                Debug.LogWarning("[BarrelLoader] 디버그 탄종이 인스펙터에 등록되지 않았습니다.");
                return;
            }

            if (ballisticCalc != null)
                ballisticCalc.SetAmmoData(data);

            if (aimController != null)
                aimController.IsLoaded = true;

            OnAmmoLoaded?.Invoke(data, GameConst.Debug.DebugAmmoCount, GameConst.Debug.DebugAmmoCount);

            Debug.Log($"[BarrelLoader] DEBUG 장전 → {data.name} ({data.Type})");
        }
#endif
    }
}
