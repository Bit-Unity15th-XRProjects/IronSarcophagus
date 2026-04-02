/*
 * ═══════════════════════════════════════════════════════════════
 *  RoleSync — 유니티 적용 가이드
 * ═══════════════════════════════════════════════════════════════
 *
 * ▣ 부착 위치
 *   - 전차(Tank) 루트 GameObject에 이 컴포넌트를 추가합니다.
 *   - 해당 오브젝트에 NetworkObject 컴포넌트도 반드시 있어야 합니다.
 *   - 서버/호스트가 Tank 프리팹을 Spawn하면 자동으로 모든 클라이언트에 동기화됩니다.
 *
 * ▣ 인스펙터 설정 (Stations 배열)
 *   Stations 배열 원소를 역할 수만큼(4개) 추가합니다.
 *
 *   [0] Role                 : Gunner
 *       Station Network Object : AimController, BarrelLoader 등이 붙은 NetworkObject
 *                               탑승 시 이 오브젝트의 Ownership이 해당 플레이어로 이전됩니다.
 *       Role Objects           : Gunner 전용 UI/비주얼 오브젝트 (NetworkBehaviour 아닌 것)
 *       Seat Transform         : 포수 좌석 위치 Transform
 *
 *   [1] Role                 : Driver
 *       Station Network Object : TankDriver 등이 붙은 NetworkObject
 *       Role Objects           : 운전수 전용 UI 오브젝트
 *       Seat Transform         : 운전수 좌석 위치 Transform
 *
 *   [2] Role                 : Loader
 *       Station Network Object : Loader 관련 NetworkObject (없으면 null)
 *       Role Objects           : 장전수 전용 UI 오브젝트
 *       Seat Transform         : 장전수 좌석 위치 Transform
 *
 *   [3] Role                 : Repair
 *       Station Network Object : Repair 관련 NetworkObject (없으면 null)
 *       Role Objects           : 수리수 전용 UI 오브젝트
 *       Seat Transform         : 수리 좌석 위치 Transform
 *
 * ▣ Ownership 기반 동작
 *   탑승 시: Station Network Object의 Ownership이 탑승 클라이언트로 이전됩니다.
 *            → AimController, TankDriver 등 NetworkBehaviour가 IsOwner = true가 됩니다.
 *   이탈 시: Ownership이 서버(Host)로 반환됩니다.
 *
 *   NetworkBehaviour 컴포넌트들은 IsOwner로 자체적으로 권한을 판단하므로
 *   SetActive를 직접 다룰 필요가 없습니다.
 *
 * ▣ Role Objects (비-NetworkBehaviour 오브젝트)
 *   Role Objects에 등록된 GameObject는 씬에서 처음에 비활성(SetActive false) 상태로 두세요.
 *   플레이어가 해당 자리에 탑승할 때 자동으로 활성화됩니다.
 *   NetworkBehaviour가 있는 오브젝트는 여기에 넣지 말고 Station Network Object로 관리하세요.
 *
 * ▣ 외부 스크립트에서 이벤트 구독 예시
 *   void Start()
 *   {
 *       RoleSync.Instance.OnLocalRoleChanged       += OnMyRoleChanged;   // 내 역할 변경
 *       RoleSync.Instance.OnStationOccupancyChanged += OnSeatChanged;    // 전체 점유 변경
 *   }
 *
 * ▣ 주의사항
 *   - RoleSync는 씬에 하나만 존재해야 합니다 (Singleton).
 *   - Tank NetworkObject가 Spawn되기 전에 RequestBoard()를 호출하면 무시됩니다.
 * ═══════════════════════════════════════════════════════════════
 */

using System;
using Unity.Netcode;
using UnityEngine;

namespace IronSarcophagus.Network
{
    /// <summary>
    /// 전차 스테이션 탑승/이탈 이벤트를 기반으로 역할과 권한을 네트워크 동기화합니다.
    /// - 탑승 시: Station NetworkObject의 Ownership을 해당 클라이언트로 이전 + UI 활성화
    /// - 이탈 시: Ownership을 서버로 반환 + UI 비활성화
    /// </summary>
    public class RoleSync : NetworkBehaviour
    {
        // ─────────────────────────────────────────
        // 역할 정의
        // ─────────────────────────────────────────
        public enum StationRole
        {
            None,
            Gunner,
            Driver,
            Loader,
            Repair
        }

        // ─────────────────────────────────────────
        // 스테이션별 설정
        // ─────────────────────────────────────────
        [Serializable]
        public class StationConfig
        {
            [Tooltip("스테이션 역할")]
            public StationRole role;

            [Tooltip("탑승 시 Ownership을 이전할 NetworkObject\n" +
                     "(AimController, TankDriver 등 NetworkBehaviour가 붙은 스테이션 오브젝트)")]
            public NetworkObject stationNetworkObject;

            [Tooltip("이 역할 담당자에게만 보이는 비-NetworkBehaviour 오브젝트 (UI 등)\n" +
                     "NetworkBehaviour가 있는 오브젝트는 넣지 마세요 — IsOwner로 자체 처리합니다.")]
            public GameObject[] roleObjects;

            [Tooltip("XR Rig를 이 위치로 텔레포트")]
            public Transform seatTransform;

            [Tooltip("이 역할 담당자에게 표시할 Outline 컴포넌트 목록\n" +
                     "탑승 시 enabled=true, 이탈 시 enabled=false로 전환됩니다.")]
            public Outline[] outlineComponents;
        }

        [Header("스테이션 설정")]
        [SerializeField] private StationConfig[] _stations;

        // ─────────────────────────────────────────
        // 네트워크 변수: 각 스테이션의 점유 클라이언트 ID
        // ulong.MaxValue = 빈 자리
        // ─────────────────────────────────────────
        private static readonly ulong k_emptySeat = ulong.MaxValue;

        private readonly NetworkVariable<ulong> _netGunnerClientId = new(k_emptySeat, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<ulong> _netDriverClientId = new(k_emptySeat, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<ulong> _netLoaderClientId = new(k_emptySeat, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<ulong> _netRepairClientId = new(k_emptySeat, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // ─────────────────────────────────────────
        // 이벤트 (StationMapUI 등 외부에서 구독)
        // ─────────────────────────────────────────
        /// <summary>스테이션 점유 상태가 변경될 때 호출됩니다. (role, clientId)</summary>
        public event Action<StationRole, ulong> OnStationOccupancyChanged;

        /// <summary>로컬 플레이어의 역할이 변경될 때 호출됩니다.</summary>
        public event Action<StationRole> OnLocalRoleChanged;

        // ─────────────────────────────────────────
        // 로컬 상태
        // ─────────────────────────────────────────
        public StationRole LocalRole { get; private set; } = StationRole.None;

        public static RoleSync Instance { get; private set; }

        // ─────────────────────────────────────────
        // 라이프사이클
        // ─────────────────────────────────────────
        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            _netGunnerClientId.OnValueChanged += OnGunnerChanged;
            _netDriverClientId.OnValueChanged  += OnDriverChanged;
            _netLoaderClientId.OnValueChanged  += OnLoaderChanged;
            _netRepairClientId.OnValueChanged  += OnRepairChanged;

            // 서버에서만: 클라이언트가 세션을 나가면 해당 ClientID를 자동으로 박탈
            if (IsServer)
                NetworkManager.Singleton.OnClientDisconnectCallback += OnClientDisconnected;

            // 초기 상태 적용
            HandleOccupancyChanged(StationRole.Gunner, _netGunnerClientId.Value);
            HandleOccupancyChanged(StationRole.Driver,  _netDriverClientId.Value);
            HandleOccupancyChanged(StationRole.Loader,  _netLoaderClientId.Value);
            HandleOccupancyChanged(StationRole.Repair,  _netRepairClientId.Value);

            // 초기 상태: UI 오브젝트 및 Outline 전부 비활성화
            foreach (var station in _stations)
            {
                foreach (var obj in station.roleObjects)
                {
                    if (obj != null)
                        obj.SetActive(false);
                }
                foreach (var outline in station.outlineComponents)
                {
                    if (outline != null)
                        outline.enabled = false;
                }
            }
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            _netGunnerClientId.OnValueChanged -= OnGunnerChanged;
            _netDriverClientId.OnValueChanged  -= OnDriverChanged;
            _netLoaderClientId.OnValueChanged  -= OnLoaderChanged;
            _netRepairClientId.OnValueChanged  -= OnRepairChanged;

            if (IsServer && NetworkManager.Singleton != null)
                NetworkManager.Singleton.OnClientDisconnectCallback -= OnClientDisconnected;

            if (Instance == this)
                Instance = null;
        }

        // 클라이언트가 세션에서 나가면 서버가 해당 ClientID를 모든 스테이션에서 제거
        void OnClientDisconnected(ulong clientId)
        {
            LeaveCurrentStationOnServer(clientId);
        }

        private void OnGunnerChanged(ulong oldClientId, ulong newClientId) => HandleOccupancyChanged(StationRole.Gunner, newClientId);
        private void OnDriverChanged(ulong oldClientId, ulong newClientId) => HandleOccupancyChanged(StationRole.Driver, newClientId);
        private void OnLoaderChanged(ulong oldClientId, ulong newClientId) => HandleOccupancyChanged(StationRole.Loader, newClientId);
        private void OnRepairChanged(ulong oldClientId, ulong newClientId) => HandleOccupancyChanged(StationRole.Repair, newClientId);

        // ─────────────────────────────────────────
        // 공개 API (클라이언트에서 호출)
        // ─────────────────────────────────────────

        /// <summary>
        /// 스테이션에 탑승을 요청합니다.
        /// StationMapUI에서 자리를 클릭할 때 호출하세요.
        /// </summary>
        public void RequestBoard(StationRole role)
        {
            if (LocalRole == role)
            {
                Debug.Log($"[RoleSync] RequestBoard: {role} 는 이미 현재 역할 — 무시");
                return;
            }
            Debug.Log($"[RoleSync] RequestBoard: role={role}, localClientId={NetworkManager.Singleton.LocalClientId} → ServerRpc 전송");
            RequestBoardServerRpc(role, NetworkManager.Singleton.LocalClientId);
        }

        /// <summary>
        /// 현재 스테이션에서 이탈을 요청합니다.
        /// </summary>
        public void RequestLeave()
        {
            if (LocalRole == StationRole.None) return;
            RequestLeaveServerRpc(LocalRole, NetworkManager.Singleton.LocalClientId);
        }

        // ─────────────────────────────────────────
        // 스테이션 상태 조회
        // ─────────────────────────────────────────

        /// <summary>해당 스테이션이 비어 있는지 반환합니다.</summary>
        public bool IsEmpty(StationRole role) => GetOccupant(role) == k_emptySeat;

        /// <summary>로컬 플레이어가 해당 스테이션에 앉아 있는지 반환합니다.</summary>
        public bool IsOccupiedByLocalPlayer(StationRole role)
            => GetOccupant(role) == NetworkManager.Singleton.LocalClientId;

        /// <summary>해당 스테이션의 점유 클라이언트 ID를 반환합니다. (빈 자리 = ulong.MaxValue)</summary>
        public ulong GetOccupant(StationRole role) => role switch
        {
            StationRole.Gunner => _netGunnerClientId.Value,
            StationRole.Driver => _netDriverClientId.Value,
            StationRole.Loader => _netLoaderClientId.Value,
            StationRole.Repair => _netRepairClientId.Value,
            _ => k_emptySeat
        };

        // ─────────────────────────────────────────
        // Server RPC
        // ─────────────────────────────────────────

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void RequestBoardServerRpc(StationRole role, ulong clientId)
        {
            Debug.Log($"[RoleSync] RequestBoardServerRpc 수신: role={role}, clientId={clientId}");
            if (!IsEmptyOnServer(role))
            {
                Debug.LogWarning($"[RoleSync] Station {role} is already occupied.");
                return;
            }

            LeaveCurrentStationOnServer(clientId);
            SetOccupantOnServer(role, clientId);
            Debug.Log($"[RoleSync] RequestBoardServerRpc 완료: role={role}, clientId={clientId} 탑승 처리됨");
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void RequestLeaveServerRpc(StationRole role, ulong clientId)
        {
            if (GetOccupantOnServer(role) == clientId)
                SetOccupantOnServer(role, k_emptySeat);
        }

        // ─────────────────────────────────────────
        // 서버 전용 헬퍼
        // ─────────────────────────────────────────

        bool IsEmptyOnServer(StationRole role) => GetOccupantOnServer(role) == k_emptySeat;

        ulong GetOccupantOnServer(StationRole role) => role switch
        {
            StationRole.Gunner => _netGunnerClientId.Value,
            StationRole.Driver => _netDriverClientId.Value,
            StationRole.Loader => _netLoaderClientId.Value,
            StationRole.Repair => _netRepairClientId.Value,
            _ => k_emptySeat
        };

        void SetOccupantOnServer(StationRole role, ulong clientId)
        {
            switch (role)
            {
                case StationRole.Gunner: _netGunnerClientId.Value = clientId; break;
                case StationRole.Driver: _netDriverClientId.Value = clientId; break;
                case StationRole.Loader: _netLoaderClientId.Value = clientId; break;
                case StationRole.Repair: _netRepairClientId.Value = clientId; break;
            }

            // Station NetworkObject의 Ownership 이전
            // 탑승 → 해당 클라이언트 / 이탈 → 서버(Host)로 반환
            TransferStationOwnership(role, clientId);
        }

        void LeaveCurrentStationOnServer(ulong clientId)
        {
            foreach (StationRole role in Enum.GetValues(typeof(StationRole)))
            {
                if (role == StationRole.None) continue;
                if (GetOccupantOnServer(role) == clientId)
                    SetOccupantOnServer(role, k_emptySeat);
            }
        }

        /// <summary>
        /// 서버에서만 호출. NetworkVariable 쓰기 권한(WritePermission.Owner)을 위해 Ownership을 이전합니다.
        /// game logic 권한 판단은 LocalRole / OnLocalRoleChanged를 사용하세요.
        /// clientId == k_emptySeat이면 서버(Host)로 반환합니다.
        /// </summary>
        void TransferStationOwnership(StationRole role, ulong clientId)
        {
            foreach (var station in _stations)
            {
                if (station.role != role) continue;
                if (station.stationNetworkObject == null)
                {
                    Debug.LogWarning($"[RoleSync] TransferStationOwnership: {role} 스테이션의 NetworkObject가 null — Ownership 이전 생략");
                    return;
                }

                ulong ownerId = clientId == k_emptySeat
                    ? NetworkManager.ServerClientId
                    : clientId;

                station.stationNetworkObject.ChangeOwnership(ownerId);
                return;
            }

            Debug.LogWarning($"[RoleSync] TransferStationOwnership: {role}에 해당하는 스테이션을 찾지 못함");
        }

        // ─────────────────────────────────────────
        // 점유 상태 변경 핸들러 (모든 클라이언트)
        // UI roleObjects만 SetActive로 처리합니다.
        // NetworkBehaviour 컴포넌트는 IsOwner로 자체 처리합니다.
        // ─────────────────────────────────────────

        void HandleOccupancyChanged(StationRole role, ulong newClientId)
        {
            ulong localId = NetworkManager.Singleton.LocalClientId;

            if (newClientId == localId)
            {
                LocalRole = role;
                SetRoleObjectsActive(role, true);
                OnLocalRoleChanged?.Invoke(role);
            }
            else if (LocalRole == role && newClientId == k_emptySeat)
            {
                LocalRole = StationRole.None;
                SetRoleObjectsActive(role, false);
                OnLocalRoleChanged?.Invoke(StationRole.None);
            }

            OnStationOccupancyChanged?.Invoke(role, newClientId);
        }

        /// <summary>
        /// UI/비주얼 전용 roleObjects를 활성/비활성합니다.
        /// NetworkBehaviour가 붙은 오브젝트는 roleObjects에 넣지 마세요.
        /// </summary>
        void SetRoleObjectsActive(StationRole role, bool active)
        {
            foreach (var station in _stations)
            {
                if (station.role != role) continue;
                foreach (var obj in station.roleObjects)
                {
                    if (obj != null)
                        obj.SetActive(active);
                }
                foreach (var outline in station.outlineComponents)
                {
                    if (outline != null)
                        outline.enabled = active;
                }
            }
        }

        // ─────────────────────────────────────────
        // 텔레포트 헬퍼 (StationMapUI에서 사용)
        // ─────────────────────────────────────────

        /// <summary>해당 역할의 좌석 Transform을 반환합니다. (텔레포트용)</summary>
        public Transform GetSeatTransform(StationRole role)
        {
            foreach (var station in _stations)
            {
                if (station.role == role)
                    return station.seatTransform;
            }
            return null;
        }
    }
}
