using System.Collections.Generic;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;

namespace IronSarcophagus
{
    /// <summary>
    /// 전차 내부 플로팅 미니맵 UI.
    /// - 자리 버튼 클릭 → XRRig 텔레포트 + 역할 전환 요청
    /// - 점유 상태 표시: 빈자리 / 내 자리 / 점유중
    /// </summary>
    public class StationMapUI : MonoBehaviour
    {
        // ─────────────────────────────────────────
        // 슬롯 설정
        // ─────────────────────────────────────────
        [System.Serializable]
        public class StationSlot
        {
            public RoleSync.StationRole role;
            public Button button;
            public Image statusIndicator;

            [Header("상태 색상")]
            public Color colorEmpty    = new Color(0.4f, 1f, 0.4f);   // 초록 — 빈 자리
            public Color colorMine     = new Color(0.3f, 0.6f, 1f);   // 파랑 — 내 자리
            public Color colorOccupied = new Color(1f, 0.3f, 0.3f);   // 빨강 — 점유중
        }

        [Header("스테이션 슬롯")]
        [SerializeField] List<StationSlot> m_Slots;

        [Header("이탈 버튼 (현재 자리에서 나가기)")]
        [SerializeField] Button m_LeaveButton;

        // XROrigin 캐시
        XROrigin m_XROrigin;

        // ─────────────────────────────────────────
        // 라이프사이클
        // ─────────────────────────────────────────
        void Start()
        {
            m_XROrigin = FindFirstObjectByType<XROrigin>();

            // 버튼 이벤트 연결
            foreach (var slot in m_Slots)
            {
                var capturedRole = slot.role;
                slot.button.onClick.AddListener(() => OnSlotClicked(capturedRole));
            }

            if (m_LeaveButton != null)
                m_LeaveButton.onClick.AddListener(OnLeaveClicked);

            // RoleSync 이벤트 구독
            if (RoleSync.Instance != null)
            {
                RoleSync.Instance.OnStationOccupancyChanged += OnOccupancyChanged;
                RefreshAllSlots();
            }
            else
            {
                // RoleSync 스폰 대기
                NetworkManager.Singleton.OnClientConnectedCallback += _ => TrySubscribeRoleSync();
            }
        }

        void OnDestroy()
        {
            if (RoleSync.Instance != null)
                RoleSync.Instance.OnStationOccupancyChanged -= OnOccupancyChanged;
        }

        // ─────────────────────────────────────────
        // 버튼 핸들러
        // ─────────────────────────────────────────

        void OnSlotClicked(RoleSync.StationRole role)
        {
            if (RoleSync.Instance == null) return;

            // 이미 내 자리이면 무시
            if (RoleSync.Instance.IsOccupiedByLocalPlayer(role)) return;

            // 점유중이면 무시
            if (!RoleSync.Instance.IsEmpty(role)) return;

            // 텔레포트
            TeleportToSeat(role);

            // 역할 전환 요청
            RoleSync.Instance.RequestBoard(role);
        }

        void OnLeaveClicked()
        {
            RoleSync.Instance?.RequestLeave();
        }

        // ─────────────────────────────────────────
        // 텔레포트
        // ─────────────────────────────────────────

        void TeleportToSeat(RoleSync.StationRole role)
        {
            if (m_XROrigin == null) return;

            Transform seat = RoleSync.Instance?.GetSeatTransform(role);
            if (seat == null) return;

            // XR Origin을 좌석 위치로 이동
            m_XROrigin.MoveCameraToWorldLocation(seat.position);
            m_XROrigin.MatchOriginUpCameraForward(seat.up, seat.forward);
        }

        // ─────────────────────────────────────────
        // 상태 갱신
        // ─────────────────────────────────────────

        void OnOccupancyChanged(RoleSync.StationRole role, ulong clientId)
        {
            RefreshSlot(role);
        }

        void TrySubscribeRoleSync()
        {
            if (RoleSync.Instance == null) return;
            RoleSync.Instance.OnStationOccupancyChanged += OnOccupancyChanged;
            RefreshAllSlots();
        }

        void RefreshAllSlots()
        {
            foreach (var slot in m_Slots)
                RefreshSlot(slot.role);
        }

        void RefreshSlot(RoleSync.StationRole role)
        {
            if (RoleSync.Instance == null) return;

            StationSlot slot = m_Slots.Find(s => s.role == role);
            if (slot == null) return;

            bool isEmpty = RoleSync.Instance.IsEmpty(role);
            bool isMine  = RoleSync.Instance.IsOccupiedByLocalPlayer(role);

            // 인디케이터 색상
            if (slot.statusIndicator != null)
            {
                slot.statusIndicator.color = isMine  ? slot.colorMine
                                           : isEmpty ? slot.colorEmpty
                                                     : slot.colorOccupied;
            }

            // 버튼 인터랙션: 빈 자리만 클릭 가능
            slot.button.interactable = isEmpty;
        }
    }
}
