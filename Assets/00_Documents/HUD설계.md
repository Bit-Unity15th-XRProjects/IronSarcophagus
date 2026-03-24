# HUD 설계 문서

> 마지막 업데이트: 2026-03-24
> 담당: JWT

---

## 1. HUD 구성 개요

역할별 전용 HUD와 전체 공용 HUD로 분리한다.

| HUD | 부착 위치 | 표시 조건 |
|-----|-----------|-----------|
| 공용 HUD | VR 화면 (월드 고정) | 항상 표시 (일부 항목 역할 조건 있음) |
| 사수 HUD | 사수석 디스플레이 | Gunner 착석 시 |
| 운전수 HUD | VR 화면 (카메라 전환 시) | Driver 착석 시 |
| 수리 HUD | 수리석 디스플레이 | Repair 착석 시 |
| 장전수 HUD | 약실 위 플로팅 or 소형 디스플레이 | Loader 착석 시 |

---

## 2. 공용 HUD

> 모든 역할군이 항상 볼 수 있는 전차 상태 디스플레이.
> 부착 위치: VR 화면 (월드 고정, 시야 내 고정 배치)

### 2-1. 항목

#### 전차 피해 상태
- 부위별 아이콘으로 표시: Hull / Turret / Engine / Barrel / AmmoRack / Track
- 손상 정도에 따라 색상 변화: 녹색(정상) → 적색(손상) → 흑색(파괴)
- 수리 진행 중 표시: 해당 부위 아이콘에 스패너(🔧) 아이콘 점멸
  - 용도: 수리역할군 본인이 아닌 다른 역할군에게 "수리 중" 상황 공유
- **표시 조건**: 수리역할군(Repair) 착석 시 OFF (수리 HUD에서 상세 확인하므로 중복 제거)

#### 미니맵
- 차체 위치와 포탑 회전각을 월드 좌표 기준으로 표기
- 역할이 바뀌어도 동일한 기준으로 표시 (혼선 방지)
- **표시 조건**: 항상 ON (역할 변경에 무관)

#### 좌석 착석 상태
- 전체 스테이션(Gunner / Driver / Loader / Repair) 착석 여부 표시
- 색상 규칙:
  - 회색: 비어있음
  - 녹색: 로컬 플레이어 착석
  - 적색: 다른 플레이어 착석
- **표시 조건**: 항상 ON

### 2-2. 데이터 연동

| 항목 | 데이터 소스 | 수신 방식 |
|------|-------------|-----------|
| 피해 상태 색상 | `TankStatus.OnPartHPChanged` (PartHPState) | 이벤트 구독 |
| 피해 상태 표시/숨김 | `RoleSync.OnLocalRoleChanged` (StationRole) | 이벤트 구독 |
| 스패너 점멸 | `TankRepairUI` or 수리 인터랙션 이벤트 | 미정 (수리 시스템 연동 후 결정) |
| 미니맵 포탑 각도 | `AimController.CurrentYaw` | Update 폴링 |
| 좌석 상태 | `RoleSync.OnStationOccupancyChanged` (StationRole, ulong) | 이벤트 구독 |

---

## 3. 사수 HUD

> 부착 위치: 사수석 디스플레이 (RenderTexture 방식)
> 표시 조건: Gunner 착석 시 활성화 (RoleSync.StationConfig.roleObjects 등록)

### 3-1. 항목

#### 수평 나침반
- 카메라(포탑) 회전 기준 수평 나침반 스트립 스크롤
- 구현: `CompassController` + `RawImageEdgeFade`

#### 장전 탄종 및 잔탄
- 현재 약실 장전 탄종 아이콘 + 이름 표시
- 잔탄 수 (약실 잔탄 / 전체 잔탄)
- 데이터 소스: `BarrelLoader.CurrentAmmoType`, `CurrentAmmoRounds`, `TotalAmmoRounds`

#### 사격 조준선 (GuideLine)
- 탄도 예측 곡선 표시 (BallisticCalc.SimulateTrajectory)
- 장전 진행도(AimBar) 겸용
- 상태별 색상:
  - 미장전: 반투명 검은색 (Inspector 필드)
  - 장전 중: 주황색 (Inspector 필드)
  - 장전 완료: 초록색 (Inspector 필드)
- AimDot: 미장전 시 OFF, 장전 상태 시 ON

#### 포탑 각도
- 수직(Pitch) / 수평(Yaw) 수치 표시
- 최고/최저 각도 도달 시 텍스트 색상 변경 고려 (미확정)
- 각도 텍스트도 장전 상태 색상과 동일하게 적용
- 데이터 소스: `AimController.CurrentYaw`, `AimController.CurrentPitch`

### 3-2. 데이터 연동

| 항목 | 데이터 소스 | 수신 방식 |
|------|-------------|-----------|
| 나침반 | `AimController.CurrentYaw` | Update 폴링 (CompassController) |
| 탄종 / 잔탄 | `BarrelLoader` | Update 폴링 |
| 조준선 / AimBar | `BarrelLoader.LoadFillRatio`, `BallisticCalc.SimulateTrajectory` | Update 폴링 |
| 포탑 각도 | `AimController.CurrentYaw / CurrentPitch` | Update 폴링 |

---

## 4. 운전수 HUD

> 부착 위치: VR 화면 (카메라 전환 시 부착)
> 표시 조건: Driver 착석 시 활성화

### 4-1. 항목

#### 수평 나침반
- 운전수 카메라 방향 기준 나침반 스트립 스크롤
- 구현: `CompassController` (사수 HUD와 동일 컴포넌트, 참조 카메라만 다름)

#### 속도 계기판
- 현재 전차 이동 속도 표시
- 데이터 소스: `TankDriver` (속도 프로퍼티)

### 4-2. 비포함 항목
- 부위 파손 표기: 공용 HUD에서 커버하므로 제외

---

## 5. 수리 HUD

> 부착 위치: 수리석 디스플레이
> 표시 조건: Repair 착석 시 활성화

### 5-1. 항목

#### 부위별 상태 상세
- 전 부위(Hull / Turret / Engine / Barrel / AmmoRack / Track) HP 수치 + 색상 표시
- 공용 HUD보다 상세한 정보 (HP 수치 포함)
- 데이터 소스: `TankStatus.OnPartHPChanged` (PartHPState)

### 5-2. 비포함 항목
- 수리 진행도 별도 UI: 공용 HUD 스패너 아이콘 점멸로 대체

---

## 6. 장전수 HUD

> 부착 위치: 약실 위 플로팅 or 소형 디스플레이 (미확정)
> 표시 조건: Loader 착석 시 활성화

### 6-1. 항목

#### 약실 잔탄 여부
- 약실이 비어있는지 여부만 표시 (장전 가능 상태 판단용)
- 데이터 소스: `BarrelLoader.CurrentAmmoRounds`

### 6-2. 미구현 (스코프 컷)
- 탄종별 재고 수: 추후 여유 시 구현 검토

---

## 7. 구현 순서 (예정)

1. `SharedHUDController` — 공용 HUD (피해 상태, 미니맵, 좌석 상태)
2. `DriverHUDController` — 속도계, 나침반 (CompassController 재사용)
3. `RepairHUDController` — 부위별 HP 상세
4. `LoaderHUDController` — 약실 잔탄 여부
5. 스패너 점멸 연동 — 수리 인터랙션 시스템 완성 후

---

## 8. 미확정 사항

| 항목 | 내용 |
|------|------|
| 포탑 각도 한계 색상 | 최고/최저 각도 도달 시 색상 변경 여부 미확정 |
| 스패너 점멸 연동 시점 | 수리 인터랙션(RepairInteraction) 완성 후 연동 |
| 장전수 HUD 부착 위치 | 약실 위 플로팅 or 소형 디스플레이 미확정 |
| 탄종별 재고 표시 | 스코프 컷 — 여유 시 추가 |
