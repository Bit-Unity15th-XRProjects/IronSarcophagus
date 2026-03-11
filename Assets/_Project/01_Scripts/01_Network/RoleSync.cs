using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Events;

namespace IronSarcophagus
{
    /// <summary>
    /// 전차 스테이션 탑승/이탈 이벤트를 기반으로 역할과 권한을 네트워크 동기화합니다.
    /// - 탑승 시: 해당 역할의 인터랙션 오브젝트 활성화
    /// - 이탈 시: 비활성화 및 자리 반환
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
            Loader
        }

        // ─────────────────────────────────────────
        // 스테이션별 설정
        // ─────────────────────────────────────────
        [Serializable]
        public class StationConfig
        {
            [Tooltip("스테이션 역할")]
            public StationRole role;

            [Tooltip("이 역할 담당자에게만 보이는 인터랙션 오브젝트들")]
            public GameObject[] roleObjects;

            [Tooltip("XR Rig를 이 위치로 텔레포트")]
            public Transform seatTransform;
        }

        [Header("스테이션 설정")]
        [SerializeField] StationConfig[] m_Stations;

        // ─────────────────────────────────────────
        // 네트워크 변수: 각 스테이션의 점유 클라이언트 ID
        // ulong.MaxValue = 빈 자리
        // ─────────────────────────────────────────
        static readonly ulong k_EmptySeat = ulong.MaxValue;

        readonly NetworkVariable<ulong> m_GunnerClientId  = new(k_EmptySeat, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        readonly NetworkVariable<ulong> m_DriverClientId  = new(k_EmptySeat, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        readonly NetworkVariable<ulong> m_LoaderClientId  = new(k_EmptySeat, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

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

            // 네트워크 변수 변경 구독
            m_GunnerClientId.OnValueChanged += (_, v) => HandleOccupancyChanged(StationRole.Gunner, v);
            m_DriverClientId.OnValueChanged  += (_, v) => HandleOccupancyChanged(StationRole.Driver,  v);
            m_LoaderClientId.OnValueChanged  += (_, v) => HandleOccupancyChanged(StationRole.Loader,  v);

            // 초기 상태 적용
            HandleOccupancyChanged(StationRole.Gunner, m_GunnerClientId.Value);
            HandleOccupancyChanged(StationRole.Driver,  m_DriverClientId.Value);
            HandleOccupancyChanged(StationRole.Loader,  m_LoaderClientId.Value);
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            m_GunnerClientId.OnValueChanged -= (_, v) => HandleOccupancyChanged(StationRole.Gunner, v);
            m_DriverClientId.OnValueChanged  -= (_, v) => HandleOccupancyChanged(StationRole.Driver,  v);
            m_LoaderClientId.OnValueChanged  -= (_, v) => HandleOccupancyChanged(StationRole.Loader,  v);
        }

        // ─────────────────────────────────────────
        // 공개 API (클라이언트에서 호출)
        // ─────────────────────────────────────────

        /// <summary>
        /// 스테이션에 탑승을 요청합니다.
        /// StationMapUI에서 자리를 클릭할 때 호출하세요.
        /// </summary>
        public void RequestBoard(StationRole role)
        {
            if (LocalRole == role) return;           // 이미 같은 역할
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
        public bool IsEmpty(StationRole role) => GetOccupant(role) == k_EmptySeat;

        /// <summary>로컬 플레이어가 해당 스테이션에 앉아 있는지 반환합니다.</summary>
        public bool IsOccupiedByLocalPlayer(StationRole role)
            => GetOccupant(role) == NetworkManager.Singleton.LocalClientId;

        /// <summary>해당 스테이션의 점유 클라이언트 ID를 반환합니다. (빈 자리 = ulong.MaxValue)</summary>
        public ulong GetOccupant(StationRole role) => role switch
        {
            StationRole.Gunner => m_GunnerClientId.Value,
            StationRole.Driver => m_DriverClientId.Value,
            StationRole.Loader => m_LoaderClientId.Value,
            _ => k_EmptySeat
        };

        // ─────────────────────────────────────────
        // Server RPC
        // ─────────────────────────────────────────

        [Rpc(SendTo.Server)]
        void RequestBoardServerRpc(StationRole role, ulong clientId)
        {
            // 이미 다른 플레이어가 자리를 점유 중이면 거부
            if (!IsEmptyOnServer(role))
            {
                Debug.LogWarning($"[RoleSync] Station {role} is already occupied.");
                return;
            }

            // 기존 역할에서 먼저 이탈
            LeaveCurrentStationOnServer(clientId);

            // 새 역할 할당
            SetOccupantOnServer(role, clientId);
        }

        [Rpc(SendTo.Server)]
        void RequestLeaveServerRpc(StationRole role, ulong clientId)
        {
            // 실제로 이 클라이언트가 해당 자리를 점유 중일 때만 해제
            if (GetOccupantOnServer(role) == clientId)
                SetOccupantOnServer(role, k_EmptySeat);
        }

        // ─────────────────────────────────────────
        // 서버 전용 헬퍼
        // ─────────────────────────────────────────

        bool IsEmptyOnServer(StationRole role) => GetOccupantOnServer(role) == k_EmptySeat;

        ulong GetOccupantOnServer(StationRole role) => role switch
        {
            StationRole.Gunner => m_GunnerClientId.Value,
            StationRole.Driver => m_DriverClientId.Value,
            StationRole.Loader => m_LoaderClientId.Value,
            _ => k_EmptySeat
        };

        void SetOccupantOnServer(StationRole role, ulong clientId)
        {
            switch (role)
            {
                case StationRole.Gunner: m_GunnerClientId.Value = clientId; break;
                case StationRole.Driver: m_DriverClientId.Value = clientId; break;
                case StationRole.Loader: m_LoaderClientId.Value = clientId; break;
            }
        }

        void LeaveCurrentStationOnServer(ulong clientId)
        {
            foreach (StationRole role in Enum.GetValues(typeof(StationRole)))
            {
                if (role == StationRole.None) continue;
                if (GetOccupantOnServer(role) == clientId)
                    SetOccupantOnServer(role, k_EmptySeat);
            }
        }

        // ─────────────────────────────────────────
        // 점유 상태 변경 핸들러 (모든 클라이언트)
        // ─────────────────────────────────────────

        void HandleOccupancyChanged(StationRole role, ulong newClientId)
        {
            ulong localId = NetworkManager.Singleton.LocalClientId;

            // 로컬 플레이어가 이 역할을 새로 배정받았을 때
            if (newClientId == localId)
            {
                LocalRole = role;
                ActivateRoleObjects(role, true);
                OnLocalRoleChanged?.Invoke(role);
            }
            // 로컬 플레이어가 이 역할에서 제거될 때
            else if (LocalRole == role && newClientId == k_EmptySeat)
            {
                LocalRole = StationRole.None;
                ActivateRoleObjects(role, false);
                OnLocalRoleChanged?.Invoke(StationRole.None);
            }

            OnStationOccupancyChanged?.Invoke(role, newClientId);
        }

        void ActivateRoleObjects(StationRole role, bool active)
        {
            foreach (var station in m_Stations)
            {
                if (station.role != role) continue;
                foreach (var obj in station.roleObjects)
                {
                    if (obj != null)
                        obj.SetActive(active);
                }
            }
        }

        // ─────────────────────────────────────────
        // 텔레포트 헬퍼 (StationMapUI에서 사용)
        // ─────────────────────────────────────────

        /// <summary>
        /// 해당 역할의 좌석 Transform을 반환합니다. (텔레포트용)
        /// </summary>
        public Transform GetSeatTransform(StationRole role)
        {
            foreach (var station in m_Stations)
            {
                if (station.role == role)
                    return station.seatTransform;
            }
            return null;
        }
    }
}
