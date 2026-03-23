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
            // 스폰 시점의 초기값으로 즉시 동기화
            SetIndicatorColor(_netIsLoaded.Value);
        }

        public override void OnNetworkDespawn()
        {
            _netIsLoaded.OnValueChanged -= OnLoadedNetworkChanged;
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
            // Loader 역할인 플레이어만 장전 가능
            if (RoleSync.Instance == null || RoleSync.Instance.LocalRole != RoleSync.StationRole.Loader) return;
            if (!args.interactableObject.transform.TryGetComponent<AmmoPack>(out var pack))
                return;

            _loadedPack = pack;

            // AmmoPack.NotifyLoaded()는 서버에서만 유효합니다.
            pack.NotifyLoaded();

            // 서버 RPC에서 색상 동기화 + AimController.IsLoaded 설정을 함께 처리합니다.
            SetLoadedServerRpc(true);
        }

        // ─── 제거 ─────────────────────────────────────────────────
        private void OnAmmoRemoved(SelectExitEventArgs args)
        {
            // Loader 역할인 플레이어만 처리
            if (RoleSync.Instance == null || RoleSync.Instance.LocalRole != RoleSync.StationRole.Loader) return;
            if (_loadedPack == null) return;

            _loadedPack.CancelLoad();
            _loadedPack = null;

            SetLoadedServerRpc(false);
        }

        // 소유자가 아닌 클라이언트(장전수)도 호출 가능하도록 Everyone 허용
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SetLoadedServerRpc(bool loaded, RpcParams rpcParams = default)
        {
            // 서버 검증: Loader 역할 보유자만 허용
            if (RoleSync.Instance != null &&
                RoleSync.Instance.GetOccupant(RoleSync.StationRole.Loader) != rpcParams.Receive.SenderClientId)
                return;

            _netIsLoaded.Value = loaded;

            // 서버는 항상 AimController NetworkObject의 Owner → IsOwner 가드 통과
            if (_aimController != null)
                _aimController.IsLoaded = loaded;

            // 장전된 탄종 데이터를 BallisticCalc에 전달 (발포 시 착탄 판정에 필요)
            if (_ballisticCalc != null)
                _ballisticCalc.SetAmmoData(loaded && _loadedPack != null ? _loadedPack.AmmoData : null);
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

            SetLoadedServerRpc(false);
        }
    }
}
