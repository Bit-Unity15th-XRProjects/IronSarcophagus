// ============================================================
// SharedHUDController — 공용 HUD 전체 제어
//
// [씬 / 프리팹 셋업]
//
// 1. 공용 HUD 루트 오브젝트에 이 컴포넌트를 추가한다.
//    (VR 화면에 고정되는 World Space Canvas 권장)
//
// 2. Inspector 연결
//    ┌─ 참조 (References) ───────────────────────────────────┐
//    │  Tank Status       : 전차 루트의 TankStatus 컴포넌트  │
//    │  Aim Controller    : AimController 컴포넌트           │
//    │  Tank Body Tf      : 전차 차체(Hull) 루트 Transform   │
//    ├─ 피해 상태 (Damage Status) ───────────────────────────┤
//    │  Damage Status Panel : 피해 상태 전체 패널 오브젝트   │
//    │  Part Damage UIs[0~5]: 부위별 UI 설정                 │
//    │    - Part            : TankPart enum 값 (단일 비트)   │
//    │    - Icon            : 부위 아이콘 Image               │
//    │    - Repair Indicator: 스패너 오브젝트 (초기 비활성)  │
//    ├─ 미니맵 (Minimap) ─────────────────────────────────────┤
//    │  Minimap Root        : 적 마커의 부모 RectTransform    │
//    │  Minimap Body Icon   : 차체 방향 아이콘 RectTransform  │
//    │  Minimap Turret Icon : 포탑 방향 아이콘 RectTransform  │
//    │  Infantry Dot Prefab : 보병 마커 (없으면 빨간 원)      │
//    │                        Tag: Enemy_Infantry             │
//    │  LightVehicle Dot    : 경차량 마커 (없으면 노란 원)    │
//    │                        Tag: Enemy_LightVehicle         │
//    │  Tank Dot Prefab     : 전차 마커 (없으면 주황 원)      │
//    │                        Tag: Enemy_Tank                 │
//    │  Minimap Radius      : UI 반지름 (픽셀), 기본값 80     │
//    │  Minimap Range       : 월드 감지 거리 (m), 기본값 200  │
//    ├─ 좌석 상태 (Seat Status) ──────────────────────────────┤
//    │  Gunner/Driver/Loader/Repair Seat Icon : 각 좌석 Image │
//    └────────────────────────────────────────────────────────┘
//
// [미니맵 기준]
//   북쪽 고정 (North-up) — 역할이 바뀌어도 맵 방향 동일
//   차체 아이콘: 월드 Y 회전 → UI Z 회전
//   포탑 아이콘: 차체 월드 Yaw + AimController.CurrentYaw (상대각)
//   적 마커 위치: delta.x = 동쪽(+X), delta.z = 북쪽(+Y)
//   Body/Turret 아이콘은 Minimap Root의 직속 자식으로 배치할 것
//
// [Tag 등록]  Unity > Edit > Project Settings > Tags and Layers 에서
//   Enemy_Infantry / Enemy_LightVehicle / Enemy_Tank 세 태그를 추가하고
//   각 적 프리팹에 설정해야 미니맵에 표시된다.
//
// [피해 상태 색상 규칙]
//   HP > 50%  → 녹색(정상)
//   HP 1~50%  → 적색(손상)
//   HP = 0    → 흑색(파괴)
//
// [스패너 점멸]
//   RepairInteraction 완성 후 SetRepairIndicator(TankPart, bool)를 외부에서 호출한다.
//   현재는 API만 준비된 상태 (미연동).
//
// [피해 상태 패널 표시 조건]
//   수리역할군(Repair) 착석 시 OFF → RepairHUDController에서 상세 확인
//
// [좌석 상태 색상 규칙]
//   회색 : 비어있음 / 녹색 : 로컬 플레이어 / 적색 : 다른 플레이어
// ============================================================

using System;
using System.Collections;
using System.Collections.Generic;
using IronSarcophagus.Core;
using IronSarcophagus.Tank.Gunner;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace IronSarcophagus.Tank.UI
{
    /// <summary>
    /// 공용 HUD 컨트롤러 (로컬 전용 MonoBehaviour).
    /// 모든 역할군이 항상 볼 수 있는 전차 상태 패널을 관리한다.
    ///
    /// 항목:
    ///   - 전차 부위별 피해 상태 (색상 + 수리 중 스패너 점멸)
    ///   - 미니맵 — North-up, 차체·포탑 방향 아이콘 + 적 마커
    ///   - 좌석 착석 상태 (회색/녹색/적색)
    ///
    /// 의존 관계:
    ///   - TankStatus.OnPartHPChanged         → 피해 상태 갱신
    ///   - RoleSync.OnLocalRoleChanged         → Repair 진입 시 피해 패널 OFF
    ///   - RoleSync.OnStationOccupancyChanged  → 좌석 상태 갱신
    ///   - AimController.CurrentYaw            → 미니맵 포탑 방향 (Update 폴링)
    /// </summary>
    public class SharedHUDController : MonoBehaviour
    {
        // ─────────────────────────────────────────────────────────
        // Inspector
        // ─────────────────────────────────────────────────────────

        [Header("참조 (References)")]
        [SerializeField] private TankStatus    _tankStatus;
        [SerializeField] private AimController _aimController;
        [Tooltip("전차 차체(Hull) 루트 Transform — 미니맵 차체 방향 계산용")]
        [SerializeField] private Transform     _tankBodyTf;

        // ─── 피해 상태 ────────────────────────────────────────────

        [Header("피해 상태 (Damage Status)")]
        [Tooltip("피해 상태 전체 패널 — Repair 착석 시 비활성화")]
        [SerializeField] private GameObject _damageStatusPanel;

        [Serializable]
        public class PartDamageUI
        {
            [Tooltip("부위 식별값 (단일 비트만 설정)")]
            public TankPart   part;
            [Tooltip("부위 아이콘 Image — 손상 정도에 따라 색상 변경")]
            public Image      icon;
            [Tooltip("수리 중 점멸할 스패너 오브젝트 — 초기 비활성 상태로 배치")]
            public GameObject repairIndicator;
        }

        [SerializeField] private PartDamageUI[] _partDamageUIs;

        [Header("피해 색상")]
        [SerializeField] private Color _colorHealthy   = new Color(0.2f, 0.8f, 0.2f);    // 녹
        [SerializeField] private Color _colorDamaged   = new Color(0.9f, 0.2f, 0.2f);    // 적
        [SerializeField] private Color _colorDestroyed = new Color(0.15f, 0.15f, 0.15f); // 흑

        [Tooltip("스패너 아이콘 점멸 간격 (초)")]
        [SerializeField] private float _repairBlinkInterval = 0.4f;

        // ─── 미니맵 ──────────────────────────────────────────────

        [Header("미니맵 (Minimap)")]
        [Tooltip("적 마커 인스턴스의 부모 RectTransform (미니맵 패널)")]
        [SerializeField] private RectTransform _minimapRoot;
        [Tooltip("차체 방향 아이콘 RectTransform — Minimap Root 직속 자식으로 배치")]
        [SerializeField] private RectTransform _minimapBodyIcon;
        [Tooltip("포탑 방향 아이콘 RectTransform — Minimap Root 직속 자식으로 배치")]
        [SerializeField] private RectTransform _minimapTurretIcon;

        [Tooltip("보병 마커 프리팹 — 없으면 빨간 원 자동 생성\nTag: Enemy_Infantry")]
        [SerializeField] private GameObject _infantryDotPrefab;
        [Tooltip("경차량 마커 프리팹 — 없으면 노란 원 자동 생성\nTag: Enemy_LightVehicle")]
        [SerializeField] private GameObject _lightVehicleDotPrefab;
        [Tooltip("전차 마커 프리팹 — 없으면 주황 원 자동 생성\nTag: Enemy_Tank")]
        [SerializeField] private GameObject _tankDotPrefab;

        [Tooltip("미니맵 UI 반지름 (픽셀)")]
        [SerializeField] private float _minimapRadius = 80f;
        [Tooltip("미니맵 표시 범위 (월드 m)")]
        [SerializeField] private float _minimapRange  = 200f;

        // ─── 좌석 상태 ───────────────────────────────────────────

        [Header("좌석 상태 (Seat Status)")]
        [SerializeField] private Image _gunnerSeatIcon;
        [SerializeField] private Image _driverSeatIcon;
        [SerializeField] private Image _loaderSeatIcon;
        [SerializeField] private Image _repairSeatIcon;

        [Header("좌석 색상")]
        [SerializeField] private Color _colorSeatEmpty = new Color(0.5f, 0.5f, 0.5f); // 회색
        [SerializeField] private Color _colorSeatLocal = new Color(0.2f, 0.8f, 0.2f); // 녹
        [SerializeField] private Color _colorSeatOther = new Color(0.9f, 0.2f, 0.2f); // 적

        // ─────────────────────────────────────────────────────────
        // 내부 상태
        // ─────────────────────────────────────────────────────────

        // 피해 상태
        private Coroutine[] _blinkCoroutines;

        // 미니맵 — 적 마커
        private const string k_TagInfantry     = "Enemy_Infantry";
        private const string k_TagLightVehicle = "Enemy_LightVehicle";
        private const string k_TagTank         = "Enemy_Tank";
        private const float  k_EnemyScanInterval = 1f;

        private readonly struct EnemyMarker
        {
            public readonly Transform  Target;
            public readonly GameObject Dot;
            public EnemyMarker(Transform t, GameObject d) { Target = t; Dot = d; }
        }

        private readonly List<EnemyMarker> _markers = new();
        private float _enemyScanTimer;

        // ─────────────────────────────────────────────────────────
        // 생애주기
        // ─────────────────────────────────────────────────────────

        private void Start()
        {
            _blinkCoroutines = new Coroutine[_partDamageUIs?.Length ?? 0];

            if (_tankStatus != null)
            {
                _tankStatus.OnPartHPChanged += HandlePartHPChanged;
                HandlePartHPChanged(_tankStatus.PartHP);
            }

            if (RoleSync.Instance != null)
            {
                RoleSync.Instance.OnLocalRoleChanged        += HandleLocalRoleChanged;
                RoleSync.Instance.OnStationOccupancyChanged += HandleOccupancyChanged;

                HandleLocalRoleChanged(RoleSync.Instance.LocalRole);
                RefreshAllSeatIcons();
            }
        }

        private void OnDestroy()
        {
            if (_tankStatus != null)
                _tankStatus.OnPartHPChanged -= HandlePartHPChanged;

            if (RoleSync.Instance != null)
            {
                RoleSync.Instance.OnLocalRoleChanged        -= HandleLocalRoleChanged;
                RoleSync.Instance.OnStationOccupancyChanged -= HandleOccupancyChanged;
            }
        }

        private void Update()
        {
            UpdateMinimap();
        }

        // ─────────────────────────────────────────────────────────
        // 공개 API
        // ─────────────────────────────────────────────────────────

        /// <summary>
        /// 수리 중인 부위의 스패너 아이콘 점멸을 제어한다.
        /// RepairInteraction 완성 후 외부에서 호출 연동.
        /// </summary>
        public void SetRepairIndicator(TankPart part, bool isRepairing)
        {
            if (_partDamageUIs == null) return;

            for (int i = 0; i < _partDamageUIs.Length; i++)
            {
                if (_partDamageUIs[i].part != part) continue;

                if (isRepairing)
                {
                    if (_blinkCoroutines[i] == null && _partDamageUIs[i].repairIndicator != null)
                        _blinkCoroutines[i] = StartCoroutine(BlinkRoutine(_partDamageUIs[i].repairIndicator));
                }
                else
                {
                    StopBlinkAt(i);
                }
                break;
            }
        }

        // ─────────────────────────────────────────────────────────
        // 피해 상태
        // ─────────────────────────────────────────────────────────

        private void HandlePartHPChanged(PartHPState state)
        {
            if (_partDamageUIs == null) return;

            foreach (var ui in _partDamageUIs)
            {
                if (ui.icon == null) continue;

                float maxHP = ui.part == TankPart.Hull ? _tankStatus.MaxHullHP : _tankStatus.MaxPartHP;
                ui.icon.color = GetDamageColor(state.Get(ui.part), maxHP);
            }
        }

        private Color GetDamageColor(float hp, float maxHP)
        {
            if (hp <= 0f)                          return _colorDestroyed;
            if (maxHP > 0f && hp / maxHP <= 0.5f)  return _colorDamaged;
            return _colorHealthy;
        }

        // ─────────────────────────────────────────────────────────
        // 역할 변경
        // ─────────────────────────────────────────────────────────

        private void HandleLocalRoleChanged(RoleSync.StationRole role)
        {
            // 수리역할군은 RepairHUDController에서 상세 확인하므로 공용 피해 패널 OFF
            if (_damageStatusPanel != null)
                _damageStatusPanel.SetActive(role != RoleSync.StationRole.Repair);
        }

        // ─────────────────────────────────────────────────────────
        // 미니맵
        // ─────────────────────────────────────────────────────────

        private void UpdateMinimap()
        {
            if (_tankBodyTf == null) return;

            float bodyWorldYaw = _tankBodyTf.eulerAngles.y;

            // 차체 아이콘 — 월드 Y 회전 → UI Z 회전 (북쪽=위 고정)
            if (_minimapBodyIcon != null)
                _minimapBodyIcon.localRotation = Quaternion.Euler(0f, 0f, -bodyWorldYaw);

            // 포탑 아이콘 — 차체 월드 Yaw + 포탑 상대 Yaw(CurrentYaw)
            if (_minimapTurretIcon != null && _aimController != null)
                _minimapTurretIcon.localRotation =
                    Quaternion.Euler(0f, 0f, -(bodyWorldYaw + _aimController.CurrentYaw));

            // 적 마커 — 1초마다 스캔 갱신
            _enemyScanTimer -= Time.deltaTime;
            if (_enemyScanTimer <= 0f)
            {
                RebuildMarkers();
                _enemyScanTimer = k_EnemyScanInterval;
            }

            PositionMarkers();
        }

        private void PositionMarkers()
        {
            if (_minimapRoot == null) return;

            Vector3 tankPos = _tankBodyTf.position;

            foreach (var m in _markers)
            {
                if (m.Target == null || m.Dot == null) continue;

                Vector3 delta = m.Target.position - tankPos;
                delta.y = 0f;
                float dist = delta.magnitude;

                m.Dot.SetActive(dist <= _minimapRange);
                if (dist > _minimapRange) continue;

                // North-up: 월드 X(동) → UI X, 월드 Z(북) → UI Y
                float mapX = delta.x / _minimapRange * _minimapRadius;
                float mapY = delta.z / _minimapRange * _minimapRadius;
                m.Dot.GetComponent<RectTransform>().anchoredPosition = new Vector2(mapX, mapY);
            }
        }

        /// <summary>태그별로 적을 스캔하고 마커 풀을 재구성합니다.</summary>
        private void RebuildMarkers()
        {
            foreach (var m in _markers)
                if (m.Dot != null) m.Dot.SetActive(false);
            _markers.Clear();

            ScanByTag(k_TagInfantry,     _infantryDotPrefab,     Color.red);
            ScanByTag(k_TagLightVehicle, _lightVehicleDotPrefab, Color.yellow);
            ScanByTag(k_TagTank,         _tankDotPrefab,         new Color(1f, 0.5f, 0f));
        }

        private void ScanByTag(string tag, GameObject prefab, Color fallbackColor)
        {
            GameObject[] found;
            try { found = GameObject.FindGameObjectsWithTag(tag); }
            catch { return; } // 태그 미등록 시 예외 방지

            foreach (var go in found)
                _markers.Add(new EnemyMarker(go.transform, CreateDot(prefab, fallbackColor)));
        }

        /// <summary>프리팹이 없으면 fallbackColor 8×8 원으로 대체합니다.</summary>
        private GameObject CreateDot(GameObject prefab, Color fallbackColor)
        {
            if (prefab != null)
                return Instantiate(prefab, _minimapRoot);

            var go = new GameObject("EnemyDot", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_minimapRoot, false);
            go.GetComponent<Image>().color = fallbackColor;
            go.GetComponent<RectTransform>().sizeDelta = new Vector2(8f, 8f);
            return go;
        }

        // ─────────────────────────────────────────────────────────
        // 좌석 상태
        // ─────────────────────────────────────────────────────────

        private void HandleOccupancyChanged(RoleSync.StationRole role, ulong clientId)
        {
            Image icon = GetSeatIcon(role);
            if (icon != null)
                icon.color = GetSeatColor(clientId);
        }

        private void RefreshAllSeatIcons()
        {
            foreach (RoleSync.StationRole role in Enum.GetValues(typeof(RoleSync.StationRole)))
            {
                if (role == RoleSync.StationRole.None) continue;
                Image icon = GetSeatIcon(role);
                if (icon != null)
                    icon.color = GetSeatColor(RoleSync.Instance.GetOccupant(role));
            }
        }

        private Color GetSeatColor(ulong clientId)
        {
            if (clientId == ulong.MaxValue) return _colorSeatEmpty;
            if (NetworkManager.Singleton != null &&
                clientId == NetworkManager.Singleton.LocalClientId) return _colorSeatLocal;
            return _colorSeatOther;
        }

        private Image GetSeatIcon(RoleSync.StationRole role) => role switch
        {
            RoleSync.StationRole.Gunner => _gunnerSeatIcon,
            RoleSync.StationRole.Driver => _driverSeatIcon,
            RoleSync.StationRole.Loader => _loaderSeatIcon,
            RoleSync.StationRole.Repair => _repairSeatIcon,
            _                           => null
        };

        // ─────────────────────────────────────────────────────────
        // 스패너 점멸
        // ─────────────────────────────────────────────────────────

        private IEnumerator BlinkRoutine(GameObject target)
        {
            while (true)
            {
                target.SetActive(true);
                yield return new WaitForSeconds(_repairBlinkInterval);
                target.SetActive(false);
                yield return new WaitForSeconds(_repairBlinkInterval);
            }
        }

        private void StopBlinkAt(int index)
        {
            if (_blinkCoroutines[index] != null)
            {
                StopCoroutine(_blinkCoroutines[index]);
                _blinkCoroutines[index] = null;
            }
            if (_partDamageUIs[index].repairIndicator != null)
                _partDamageUIs[index].repairIndicator.SetActive(false);
        }
    }
}
