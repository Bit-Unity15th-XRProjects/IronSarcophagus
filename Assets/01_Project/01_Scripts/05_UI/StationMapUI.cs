/*
 * ═══════════════════════════════════════════════════════════════
 *  StationMapUI — 유니티 적용 가이드
 * ═══════════════════════════════════════════════════════════════
 *
 * ▣ 부착 위치
 *   - 전차 내부에 띄울 World Space Canvas의 루트 GameObject에 부착합니다.
 *   - RoleSync가 먼저 씬에 존재해야 합니다 (Tank NetworkObject에 부착).
 *
 * ▣ 씬/캔버스 구성 예시
 *   [Canvas] (Render Mode: World Space, 전차 내부 적당한 위치에 배치)
 *    └─ [StationMapUI]  ← 이 스크립트 부착
 *        ├─ GunnerSlot
 *        │   ├─ Button        ← m_Slots[0].button
 *        │   └─ StatusImage   ← m_Slots[0].statusIndicator
 *        ├─ DriverSlot
 *        │   ├─ Button        ← m_Slots[1].button
 *        │   └─ StatusImage   ← m_Slots[1].statusIndicator
 *        ├─ LoaderSlot
 *        │   ├─ Button        ← m_Slots[2].button
 *        │   └─ StatusImage   ← m_Slots[2].statusIndicator
 *        ├─ RepairSlot
 *        │   ├─ Button        ← m_Slots[3].button
 *        │   └─ StatusImage   ← m_Slots[3].statusIndicator
 *        └─ LeaveButton       ← m_LeaveButton (현재 자리 이탈)
 *
 * ▣ 인스펙터 설정
 *   [Stations Slots] 배열
 *     각 슬롯마다:
 *       Role             : Gunner / Driver / Loader / Repair 중 선택
 *       Button           : 해당 자리 클릭 버튼 오브젝트
 *       Status Indicator : 자리 색상을 표시할 Image 오브젝트
 *       Color Empty      : 빈 자리 색 (기본 초록)
 *       Color Mine       : 내 자리 색 (기본 파랑)
 *       Color Occupied   : 타인 점유 색 (기본 빨강)
 *
 *   [Leave Button]
 *     현재 탑승 중인 자리에서 나갈 때 누르는 버튼
 *
 * ▣ 동작 흐름
 *   1. 플레이어가 슬롯 버튼 클릭
 *   2. 빈 자리이면 → XR Origin을 해당 좌석으로 텔레포트
 *   3. RoleSync.RequestBoard() 호출 → 서버에서 역할 배정
 *   4. NetworkVariable 변경 → 모든 클라이언트의 슬롯 색상 자동 갱신
 *
 * ▣ 주의사항
 *   - Button 컴포넌트는 반드시 World Space Canvas 하위에 있어야 XR Ray로 클릭됩니다.
 *   - XRRig(XROrigin)가 씬에 없으면 텔레포트가 작동하지 않습니다.
 * ═══════════════════════════════════════════════════════════════
 */

using System.Collections.Generic;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;
using IronSarcophagus.Network;

namespace IronSarcophagus.UI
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
            
            
        }

        [Header("스테이션 슬롯")]
        [SerializeField] List<StationSlot> m_Slots;

        [Header("이탈 버튼 (현재 자리에서 나가기)")]
        [SerializeField] Button m_LeaveButton;

        [Header("색 설정")]
        public Color colorEmpty    = new Color(0.4f, 1f, 0.4f, 1f);   // 초록 — 빈 자리
        public Color colorMine     = new Color(0.3f, 0.6f, 1f, 1f);   // 파랑 — 내 자리
        public Color colorOccupied = new Color(1f, 0.3f, 0.3f, 1f);   // 빨강 — 점유중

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
                slot.statusIndicator.color = isMine  ? colorMine
                                           : isEmpty ? colorEmpty
                                                     : colorOccupied;
            }

            // 버튼 인터랙션: 빈 자리만 클릭 가능
            slot.button.interactable = isEmpty;
        }
    }
}
