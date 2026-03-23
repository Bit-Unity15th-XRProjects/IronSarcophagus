// ============================================================
// [유니티 설정 방법]
//
// 1. Canvas 산하 빈 GameObject에 TankRepairUI 컴포넌트를 부착한다.
//
// 2. 인스펙터 설정
//    ┌─ References ─────────────────────────────────────────┐
//    │  Tank Status : TankStatus 컴포넌트 (같은 전차)       │
//    └──────────────────────────────────────────────────────┘
//    ┌─ Part Slots (5개 직접 추가) ─────────────────────────┐
//    │  각 Slot 마다 설정:                                  │
//    │    Part       : Engine / Turret / Barrel / AmmoRack / Track │
//    │    Button     : 해당 부위 Button UI                  │
//    │    Status Image : 색상이 바뀔 Image (버튼 배경 등)   │
//    │    Hp Label   : "30 / 50" 표시할 TMP_Text (선택)     │
//    └──────────────────────────────────────────────────────┘
//
// 3. 버튼 클릭 이벤트는 코드에서 자동 등록 — Inspector OnClick 비워둔다.
//
// 4. 권장 Canvas 구조 예시
//    Canvas
//    └─ RepairPanel (TankRepairUI)
//       ├─ EngineSlot
//       │   ├─ StatusImage (Image)  ← 색상 변경 대상
//       │   ├─ Button
//       │   └─ HpLabel (TMP_Text)
//       ├─ TurretSlot …
//       └─ …
// ============================================================

using System;
using IronSarcophagus.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace IronSarcophagus.Tank
{
    public class TankRepairUI : MonoBehaviour
    {
        // ─── 참조 ─────────────────────────────────────────────
        [Header("References")]
        [SerializeField] private TankStatus _tankStatus;

        // ─── 슬롯 ─────────────────────────────────────────────
        [Header("Part Slots")]
        [SerializeField] private PartRepairSlot[] _slots;

        // ─── 생애주기 ─────────────────────────────────────────
        private void OnEnable()
        {
            if (_tankStatus == null) return;
            _tankStatus.OnPartHPChanged += RefreshAll;

            foreach (var slot in _slots)
                slot.Button.onClick.AddListener(slot.CreateRepairAction(_tankStatus));

            RefreshAll(_tankStatus.PartHP);
        }

        private void OnDisable()
        {
            if (_tankStatus != null)
                _tankStatus.OnPartHPChanged -= RefreshAll;

            foreach (var slot in _slots)
                slot.Button.onClick.RemoveAllListeners();
        }

        // ─── 갱신 ─────────────────────────────────────────────
        private void RefreshAll(PartHPState state)
        {
            foreach (var slot in _slots)
                slot.Refresh(state, _tankStatus.MaxPartHP);
        }
    }

    // ══════════════════════════════════════════════════════════════

    /// <summary>
    /// 부위 하나에 대응하는 UI 슬롯. Inspector에서 직접 구성한다.
    /// </summary>
    [Serializable]
    public class PartRepairSlot
    {
        [Tooltip("수리할 부위")]
        public TankPart Part;

        [Tooltip("수리 버튼")]
        public Button Button;

        [Tooltip("HP 비율에 따라 색상이 바뀔 Image (빨강 ↔ 초록)")]
        public Image StatusImage;

        [Tooltip("HP 텍스트 (예: 30 / 50). 없으면 생략.")]
        public TMP_Text HpLabel;

        /// <summary>버튼 클릭 시 실행할 델리게이트를 생성한다.</summary>
        public UnityEngine.Events.UnityAction CreateRepairAction(TankStatus status)
            => () => status.RepairPartServerRpc(Part);

        /// <summary>현재 PartHPState로 UI를 갱신한다.</summary>
        public void Refresh(PartHPState state, float maxPartHP)
        {
            float current = state.Get(Part);
            float ratio   = maxPartHP > 0f ? current / maxPartHP : 0f;

            // 빨강(파괴) → 초록(완전 회복) 선형 보간
            if (StatusImage != null)
                StatusImage.color = Color.Lerp(Color.red, Color.green, ratio);

            if (HpLabel != null)
                HpLabel.text = $"{Mathf.CeilToInt(current)} / {Mathf.CeilToInt(maxPartHP)}";

            // HP가 최대치 미만일 때만 수리 버튼 활성화
            if (Button != null)
                Button.interactable = current < maxPartHP;
        }
    }
}
