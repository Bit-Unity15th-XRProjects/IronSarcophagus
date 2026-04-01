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
//    - Socket            : 이 GameObject에 달린 XRSocketInteractor 자동 연결됨
//
// 3. AmmoPack 프리팹 설정 확인
//    - InteractionLayerMask가 소켓과 일치해야 삽입됩니다.
//
// [네트워크 동작]
//    - XR 소켓 이벤트는 로컬에서 발생 → SetLoadedServerRpc 로 서버에 전달
//    - 서버가 _netIsLoaded / _netLoadedPackId(NetworkVariable) 를 갱신
//    - _netLoadedPackId OnValueChanged → 모든 클라이언트가 _loadedPack 참조 동기화
//    - HUD 프로퍼티(CurrentAmmoRounds 등)는 _loadedPack 기반으로 모든 클라이언트에서 정상 동작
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
    /// NetworkVariable 로 모든 클라이언트에 동기화합니다.
    ///
    /// 의존 관계:
    ///   - XRSocketInteractor  → selectEntered / selectExited 이벤트 구독
    ///   - AmmoPack            → NotifyLoaded() / CancelLoad() 호출 (서버에서만)
    ///   - AimController       → IsLoaded 플래그 설정
    ///   - NetworkVariable     → _netIsLoaded / _netLoadedPackId 로 상태 전파
    /// </summary>
    [RequireComponent(typeof(XRSocketInteractor))]
    public class BarrelLoader : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private AimController _aimController;
        [SerializeField] private BallisticCalc  _ballisticCalc;

        // 서버에서만 쓰고, 모든 클라이언트가 읽습니다.
        private readonly NetworkVariable<bool> _netIsLoaded = new(false,
            NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // 현재 장전된 AmmoPack의 NetworkObjectId. 0 = 미장전.
        // OnValueChanged → 모든 클라이언트가 _loadedPack 참조를 갱신해 HUD 프로퍼티를 정상 반환합니다.
        private readonly NetworkVariable<ulong> _netLoadedPackId = new(0,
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
        }

        public override void OnNetworkSpawn()
        {
            // _netLoadedPackId 변경 시 모든 클라이언트에서 _loadedPack 참조 갱신
            _netLoadedPackId.OnValueChanged += OnLoadedPackIdChanged;

            // 늦게 참가한 클라이언트: 이미 장전 중이면 즉시 _loadedPack 설정
            if (_netLoadedPackId.Value != 0)
                OnLoadedPackIdChanged(0, _netLoadedPackId.Value);

            // 서버에서만 발사 이벤트 구독 — FireSystem._barrelLoader 인스턴스 불일치 문제 우회
            if (IsServer && _aimController != null)
                _aimController.OnFireRequested += NotifyFired;
        }

        public override void OnNetworkDespawn()
        {
            _netLoadedPackId.OnValueChanged -= OnLoadedPackIdChanged;
            if (_aimController != null)
                _aimController.OnFireRequested -= NotifyFired;
        }

        public override void OnDestroy()
        {
            if (_socket == null) return;
            _socket.selectEntered.RemoveListener(OnAmmoInserted);
            _socket.selectExited.RemoveListener(OnAmmoRemoved);
        }

        // ─── 팩 ID 변경 → _loadedPack 참조 갱신 (모든 클라이언트) ──────
        // Bug Fix #2: _loadedPack을 서버가 권한적으로 설정한 팩 ID 기반으로 갱신해
        //             Loader가 아닌 클라이언트(Gunner 등)에서도 HUD 프로퍼티가 정상 반환되도록 합니다.
        private void OnLoadedPackIdChanged(ulong _, ulong newId)
        {
            if (newId == 0 || !NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(newId, out var netObj))
            {
                _loadedPack = null;
                return;
            }
            _loadedPack = netObj.GetComponent<AmmoPack>();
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

            // Bug Fix #1: pack.NotifyLoaded()를 클라이언트에서 직접 호출하지 않습니다.
            // 호스트가 Loader일 때 NotifyLoaded()가 _netIsLoaded.Value를 먼저 true로 설정하면
            // SetLoadedServerRpc의 중복 방지 체크에서 조기 반환되어 _aimController.IsLoaded가
            // 미설정되는 버그가 있었습니다. 서버가 SetLoadedServerRpc 내에서 호출하도록 위임합니다.
            SetLoadedServerRpc(true, pack.NetworkObjectId);
        }

        // ─── 제거 ─────────────────────────────────────────────────
        private void OnAmmoRemoved(SelectExitEventArgs args)
        {
            // Loader 역할인 플레이어만 처리
            if (RoleSync.Instance == null || RoleSync.Instance.LocalRole != RoleSync.StationRole.Loader) return;

            // _loadedPack은 OnLoadedPackIdChanged로 갱신됩니다.
            // null이면 이미 서버가 장전 해제를 처리한 것이므로 RPC 불필요.
            if (_loadedPack == null) return;

            SetLoadedServerRpc(false, 0);
        }

        // 소유자가 아닌 클라이언트(장전수)도 호출 가능하도록 InvokePermission = Everyone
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
                _netLoadedPackId.Value = ammoPackId; // → 모든 클라이언트 OnLoadedPackIdChanged 트리거
            }
            else
            {
                if (_loadedPack != null) _loadedPack.CancelLoad();
                _loadedPack = null;
                _netLoadedPackId.Value = 0; // → 모든 클라이언트 _loadedPack = null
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
                _netLoadedPackId.Value = 0; // → 모든 클라이언트 _loadedPack = null
                if (_aimController != null) _aimController.IsLoaded = false;
                if (_ballisticCalc != null) _ballisticCalc.SetAmmoData(null);
                _loadedPack = null;
            }
        }
    }
}
