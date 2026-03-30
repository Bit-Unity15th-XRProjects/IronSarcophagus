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
 *        │   ├─ Button        ← _slots[0].button
 *        │   └─ StatusImage   ← _slots[0].statusIndicator
 *        ├─ DriverSlot
 *        │   ├─ Button        ← _slots[1].button
 *        │   └─ StatusImage   ← _slots[1].statusIndicator
 *        ├─ LoaderSlot
 *        │   ├─ Button        ← _slots[2].button
 *        │   └─ StatusImage   ← _slots[2].statusIndicator
 *        ├─ RepairSlot
 *        │   ├─ Button        ← _slots[3].button
 *        │   └─ StatusImage   ← _slots[3].statusIndicator
 *        └─ LeaveButton       ← _leaveButton (현재 자리 이탈)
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

using System.Collections;
using System.Collections.Generic;
using IronSarcophagus.Network;
using IronSarcophagus.Tank;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;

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
        [SerializeField] List<StationSlot> _slots;

        [Header("이탈 버튼 (현재 자리에서 나가기)")]
        [SerializeField] Button _leaveButton;

        [Header("색 설정")]
        public Color colorEmpty    = new Color(0.4f, 1f, 0.4f, 1f);   // 초록 — 빈 자리
        public Color colorMine     = new Color(0.3f, 0.6f, 1f, 1f);   // 파랑 — 내 자리
        public Color colorOccupied = new Color(1f, 0.3f, 0.3f, 1f);   // 빨강 — 점유중

        // XROrigin 캐시
        XROrigin _xrOrigin;
        bool _roleSyncSubscribed;

        // ─────────────────────────────────────────
        // 라이프사이클
        // ─────────────────────────────────────────
        void Awake()
        {
            // SetActive(false) 시에도 구독이 유지되어야 하므로 OnEnable이 아닌 Awake에서 구독.
            TankDriver.OnLocalDriveStarted += OnDriveStarted;
            TankDriver.OnLocalDriveStopped += OnDriveStopped;
        }

        void Start()
        {
            _xrOrigin = FindFirstObjectByType<XROrigin>();

            // 버튼 이벤트 연결
            foreach (var slot in _slots)
            {
                var capturedRole = slot.role;
                slot.button.onClick.AddListener(() => OnSlotClicked(capturedRole));
            }

            if (_leaveButton != null)
                _leaveButton.onClick.AddListener(OnLeaveClicked);
        }

        void OnEnable()
        {
            // RoleSync 준비 전에 버튼 클릭이 들어오지 않도록 먼저 비활성화
            SetSlotsInteractable(false);

            // Canvas가 활성화될 때마다 구독 시도
            // (비활성화 시 코루틴이 중단되므로 OnEnable에서 재시작)
            if (!TrySubscribeRoleSync())
                StartCoroutine(WaitForRoleSync());
        }

        void OnDisable()
        {
            StopAllCoroutines();
            if (RoleSync.Instance != null)
                RoleSync.Instance.OnStationOccupancyChanged -= OnOccupancyChanged;
            _roleSyncSubscribed = false;
        }

        void OnDestroy()
        {
            TankDriver.OnLocalDriveStarted -= OnDriveStarted;
            TankDriver.OnLocalDriveStopped -= OnDriveStopped;

            if (RoleSync.Instance != null)
                RoleSync.Instance.OnStationOccupancyChanged -= OnOccupancyChanged;
        }

        void OnDriveStarted() => gameObject.SetActive(false);
        void OnDriveStopped() => gameObject.SetActive(true);

        // ─────────────────────────────────────────
        // 버튼 핸들러
        // ─────────────────────────────────────────

        void OnSlotClicked(RoleSync.StationRole role)
        {
            Debug.Log($"[StationMapUI] OnSlotClicked: role={role}, localClientId={Unity.Netcode.NetworkManager.Singleton?.LocalClientId}");

            if (RoleSync.Instance == null)
            {
                Debug.LogWarning("[StationMapUI] OnSlotClicked: RoleSync.Instance is null — 무시");
                return;
            }

            if (RoleSync.Instance.IsOccupiedByLocalPlayer(role))
            {
                Debug.Log($"[StationMapUI] OnSlotClicked: {role} 는 이미 내 자리 — 무시");
                return;
            }

            if (!RoleSync.Instance.IsEmpty(role))
            {
                Debug.Log($"[StationMapUI] OnSlotClicked: {role} 는 점유중 — 무시");
                return;
            }

            Debug.Log($"[StationMapUI] OnSlotClicked: {role} 자리 탑승 요청");
            TeleportToSeat(role);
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
            if (_xrOrigin == null) return;

            Transform seat = RoleSync.Instance?.GetSeatTransform(role);
            if (seat == null) return;

            // XR Origin을 좌석 위치로 이동
            _xrOrigin.MoveCameraToWorldLocation(seat.position);
            _xrOrigin.MatchOriginUpCameraForward(seat.up, seat.forward);
        }

        // ─────────────────────────────────────────
        // 상태 갱신
        // ─────────────────────────────────────────

        void OnOccupancyChanged(RoleSync.StationRole role, ulong clientId)
        {
            RefreshSlot(role);
        }

        bool TrySubscribeRoleSync()
        {
            if (RoleSync.Instance == null) return false;
            RoleSync.Instance.OnStationOccupancyChanged += OnOccupancyChanged;
            _roleSyncSubscribed = true;
            Debug.Log("[StationMapUI] RoleSync 구독 완료, 슬롯 초기화");
            RefreshAllSlots();
            return true;
        }

        IEnumerator WaitForRoleSync()
        {
            // 0.5초 폴링 대신 WaitUntil 사용 — Instance가 설정되는 즉시 다음 프레임에 반응
            yield return new WaitUntil(() => RoleSync.Instance != null);
            TrySubscribeRoleSync();
        }

        void SetSlotsInteractable(bool interactable)
        {
            foreach (var slot in _slots)
                if (slot.button != null) slot.button.interactable = interactable;
        }

        void RefreshAllSlots()
        {
            foreach (var slot in _slots)
                RefreshSlot(slot.role);
        }

        void RefreshSlot(RoleSync.StationRole role)
        {
            if (RoleSync.Instance == null) return;

            StationSlot slot = _slots.Find(s => s.role == role);
            if (slot == null) return;

            bool isEmpty = RoleSync.Instance.IsEmpty(role);
            bool isMine  = RoleSync.Instance.IsOccupiedByLocalPlayer(role);

            Debug.Log($"[StationMapUI] RefreshSlot: role={role}, isEmpty={isEmpty}, isMine={isMine}, button.interactable→{isEmpty}");

            // 인디케이터 색상
            if (slot.statusIndicator != null)
            {
                slot.statusIndicator.color = isMine  ? colorMine
                                           : isEmpty ? colorEmpty
                                                     : colorOccupied;
            }

            // 버튼 인터랙션: 빈 자리만 클릭 가능
            if (slot.button != null)
                slot.button.interactable = isEmpty;
        }
    }
}
