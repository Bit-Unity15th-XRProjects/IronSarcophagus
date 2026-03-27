// ============================================================
// BarrelLoader — XR 소켓에 AmmoPack 삽입/제거를 감지하여
//               장전 상태를 서버 권한으로 동기화합니다.
//
// [씬 / 프리팹 셋업]
//
// 1. 소켓 GameObject에 XRSocketInteractor 추가
//    - Interaction Layer Mask : 탄 박스와 동일한 레이어
//    - Show Interactable Hover Meshes : true (삽입 위치 미리보기)
//
// 2. BarrelLoader 컴포넌트 인스펙터 설정
//    - Aim Controller    : AimController 컴포넌트 연결 (포수 GameObject)
//    - Loaded Indicator  : 색상을 표시할 Renderer 연결 (장전:초록 / 미장전:빨강)
//    - Socket            : 이 GameObject에 달린 XRSocketInteractor 자동 연결됨
//
// 3. AmmoPack 프리팹 설정 확인
//    - InteractionLayerMask가 소켓과 일치해야 삽입됩니다.
//
// [네트워크 동작]
//    - XR 소켓 이벤트는 로컬에서 발생 → SetLoadedServerRpc 로 서버에 전달
//    - 서버가 _netIsLoaded(NetworkVariable) 를 갱신
//    - 모든 클라이언트가 OnValueChanged 콜백으로 색상 동기화
// ============================================================

using IronSarcophagus.Core;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using IronSarcophagus.Network;

namespace IronSarcophagus.Tank.Gunner
{
    /// <summary>
    /// 포신 약실 소켓 — AmmoPack 삽입/제거를 감지해 AimController의 장전 상태를 갱신하고
    /// NetworkVariable 로 장전 표시 색상을 모든 클라이언트에 동기화합니다.
    ///
    /// 의존 관계:
    ///   - XRSocketInteractor  → selectEntered / selectExited 이벤트 구독
    ///   - AmmoPack            → NotifyLoaded() / CancelLoad() 호출 (서버에서만)
    ///   - AimController       → IsLoaded 플래그 설정
    ///   - NetworkVariable     → _netIsLoaded 로 색상 상태 전파
    /// </summary>
    [RequireComponent(typeof(XRSocketInteractor))]
    public class BarrelLoader : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private AimController _aimController;
        [SerializeField] private BallisticCalc  _ballisticCalc;
        [SerializeField] private Renderer _loadedIndicator;

        private static readonly Color k_loadedColor   = Color.green;
        private static readonly Color k_unloadedColor = Color.red;

        // 서버에서만 쓰고, 모든 클라이언트가 읽습니다.
        // 값이 바뀌면 OnValueChanged 로 자동 전파되어 색상을 동기화합니다.
        private readonly NetworkVariable<bool> _netIsLoaded = new(false,
            NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private XRSocketInteractor _socket;
        private AmmoPack _loadedPack;

        // ─── HUD 공개 프로퍼티 ────────────────────────────────────
        /// <summary>현재 장전된 탄종. 미장전 시 default(APFSDS).</summary>
        public AmmoType CurrentAmmoType   => _loadedPack != null ? _loadedPack.AmmoData.Type : default;

        /// <summary>현재 장전된 탄 박스의 잔탄. 미장전 시 0.</summary>
        public int      CurrentAmmoRounds => _loadedPack != null ? _loadedPack.CurrentRounds : 0;

        /// <summary>현재 장전된 탄 박스의 총 장탄수. 미장전 시 0.</summary>
        public int      TotalAmmoRounds   => _loadedPack != null ? _loadedPack.TotalRounds   : 0;

        private void Awake()
        {
            _socket = GetComponent<XRSocketInteractor>();
            _socket.selectEntered.AddListener(OnAmmoInserted);
            _socket.selectExited.AddListener(OnAmmoRemoved);
            SetIndicatorColor(false); // 네트워크 스폰 전 초기값
        }

        public override void OnNetworkSpawn()
        {
            _netIsLoaded.OnValueChanged += OnLoadedNetworkChanged;
            SetIndicatorColor(_netIsLoaded.Value);

            // 서버에서만 발사 이벤트 구독 — FireSystem._barrelLoader 인스턴스 불일치 문제 우회
            if (IsServer && _aimController != null)
                _aimController.OnFireRequested += NotifyFired;
        }

        public override void OnNetworkDespawn()
        {
            _netIsLoaded.OnValueChanged -= OnLoadedNetworkChanged;

            if (_aimController != null)
                _aimController.OnFireRequested -= NotifyFired;
        }

        public override void OnDestroy()
        {
            if (_socket == null) return;
            _socket.selectEntered.RemoveListener(OnAmmoInserted);
            _socket.selectExited.RemoveListener(OnAmmoRemoved);
        }

        private void OnLoadedNetworkChanged(bool prev, bool current) => SetIndicatorColor(current);

        private void SetIndicatorColor(bool loaded)
        {
            if (_loadedIndicator == null) return;
            _loadedIndicator.material.color = loaded ? k_loadedColor : k_unloadedColor;
        }

        // ─── 삽입 ─────────────────────────────────────────────────
        private void OnAmmoInserted(SelectEnterEventArgs args)
        {
            var localRole = RoleSync.Instance?.LocalRole;
            Debug.Log($"[BarrelLoader] OnAmmoInserted: localRole={localRole}, IsServer={IsServer}");

            // Loader 역할인 플레이어만 장전 가능
            if (RoleSync.Instance == null || RoleSync.Instance.LocalRole != RoleSync.StationRole.Loader)
            {
                Debug.Log("[BarrelLoader] OnAmmoInserted: Loader 역할 아님 — 무시");
                return;
            }
            if (!args.interactableObject.transform.TryGetComponent<AmmoPack>(out var pack))
            {
                Debug.LogWarning("[BarrelLoader] OnAmmoInserted: AmmoPack 컴포넌트 없음 — 무시");
                return;
            }

            Debug.Log($"[BarrelLoader] OnAmmoInserted: AmmoPack NetworkObjectId={pack.NetworkObjectId} → SetLoadedServerRpc 호출");

            // 이미 다른 탄이 구독 중이면 해제 후 교체
            if (_loadedPack != null)
                _loadedPack.OnRoundsChanged -= OnLoadedPackRoundsChanged;

            _loadedPack = pack;
            _loadedPack.OnRoundsChanged += OnLoadedPackRoundsChanged;

            pack.NotifyLoaded();
            SetLoadedServerRpc(true, pack.NetworkObjectId);
        }

        // ─── 제거 ─────────────────────────────────────────────────
        private void OnAmmoRemoved(SelectExitEventArgs args)
        {
            // Loader 역할인 플레이어만 처리
            if (RoleSync.Instance == null || RoleSync.Instance.LocalRole != RoleSync.StationRole.Loader) return;
            if (_loadedPack == null) return;

            _loadedPack.OnRoundsChanged -= OnLoadedPackRoundsChanged;
            _loadedPack.CancelLoad();
            _loadedPack = null;

            SetLoadedServerRpc(false, 0);
        }

        // ─── 잔탄 소진 감지 ───────────────────────────────────────
        private void OnLoadedPackRoundsChanged(int current, int total)
        {
            if (current > 0) return;

            _loadedPack.OnRoundsChanged -= OnLoadedPackRoundsChanged;
            _loadedPack = null;
            SetLoadedServerRpc(false, 0);
        }

        // 소유자가 아닌 클라이언트(장전수)도 호출 가능하도록 RequireOwnership = false
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SetLoadedServerRpc(bool loaded, ulong ammoPackId, RpcParams rpcParams = default)
        {
            Debug.Log($"[BarrelLoader] SetLoadedServerRpc 수신: loaded={loaded}, ammoPackId={ammoPackId}, senderClientId={rpcParams.Receive.SenderClientId}");

            // 서버 검증: Loader 역할 보유자만 허용
            ulong loaderOccupant = RoleSync.Instance != null
                ? RoleSync.Instance.GetOccupant(RoleSync.StationRole.Loader)
                : ulong.MaxValue;
            if (RoleSync.Instance != null && loaderOccupant != rpcParams.Receive.SenderClientId)
            {
                Debug.LogWarning($"[BarrelLoader] SetLoadedServerRpc: 권한 없음 — loaderOccupant={loaderOccupant}, sender={rpcParams.Receive.SenderClientId}");
                return;
            }

            // 이미 장전된 상태에서 중복 장전 요청 무시
            if (loaded && _netIsLoaded.Value) return;

            if (loaded)
            {
                if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(ammoPackId, out var netObj)) return;
                _loadedPack = netObj.GetComponent<AmmoPack>();
                if (_loadedPack != null) _loadedPack.NotifyLoaded();
            }
            else
            {
                if (_loadedPack != null) _loadedPack.CancelLoad();
                _loadedPack = null;
            }

            _netIsLoaded.Value = loaded;

            if (_aimController != null)
                _aimController.IsLoaded = loaded;
            else
                Debug.LogWarning("[BarrelLoader] SetLoadedServerRpc: _aimController is null — IsLoaded 미설정");

            if (_ballisticCalc != null)
                _ballisticCalc.SetAmmoData(loaded && _loadedPack != null ? _loadedPack.AmmoData : null);

            Debug.Log($"[BarrelLoader] SetLoadedServerRpc 완료: _netIsLoaded={_netIsLoaded.Value}, AimController.IsLoaded={_aimController?.IsLoaded}");
        }

        /// <summary>
        /// AimController.OnFireRequested 구독 콜백 (서버에서만 실행).
        /// 잔탄을 1 차감하고, 소진 시 즉시 장전 상태를 해제합니다.
        /// </summary>
        private void NotifyFired()
        {
            if (!IsServer || _loadedPack == null) return;

            // OnRoundsChanged 콜백이 동기적으로 _loadedPack을 null로 만들 수 있으므로 미리 저장
            var pack = _loadedPack;
            pack.NotifyFired();

            if (pack.IsEmpty)
            {
                _netIsLoaded.Value = false;
                if (_aimController != null) _aimController.IsLoaded = false;
                if (_ballisticCalc != null) _ballisticCalc.SetAmmoData(null);
                _loadedPack = null;
            }
        }
    }
}
