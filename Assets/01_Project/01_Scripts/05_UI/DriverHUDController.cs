// ============================================================
// DriverHUDController — 운전수 HUD 제어
//
// [씬 / 프리팹 셋업]
//
// 1. 공용 SharedHUD Canvas와 별개로 운전수 전용 Canvas를 만든다.
//    XR Origin 직속 자식으로 배치 (VR 화면 고정)
//    → 핸들 Grab 시 활성화, Release 시 비활성화
//    → RoleSync.StationRole.Driver 착석 시에도 활성화
//
// 2. Inspector 연결
//    ┌─ 참조 (References) ────────────────────────────────────┐
//    │  Tank Driver   : TankDriver 컴포넌트                   │
//    │  Compass       : CompassController 컴포넌트            │
//    │                  (Heading Tf = 전차 차체 Transform)    │
//    ├─ 속도 계기판 (Speed Gauge) ─────────────────────────────┤
//    │  Speed Text    : 속도 수치 TMP (예: "42 km/h")        │
//    │  Speed Slider  : Unity Slider (Min=0, Max=1, No Handle)│
//    │  Direction Text: 전후진 표시 TMP ("FWD" / "REV")      │
//    ├─ 색상 (Colors) ─────────────────────────────────────────┤
//    │  Color Forward : 전진 색상 (기본 녹)                   │
//    │  Color Reverse : 후진 색상 (기본 황)                   │
//    └────────────────────────────────────────────────────────┘
//
// [속도 단위]
//    _speedUnit = 3.6  → m/s → km/h 변환
//    Inspector에서 1로 설정 시 m/s 그대로 표시
//
// [나침반]
//    CompassController가 이미 UV 스크롤을 처리하므로
//    이 컴포넌트는 컴패스 활성화 여부만 관리한다.
//    CompassController의 Heading Tf에는 전차 차체 Transform을 연결할 것.
//    (XR 카메라가 아닌 차체 기준으로 방향 표시)
//
// [활성화 조건]
//    핸들 Grab (TankDriver.IsDriving) 시 HUD 전체 표시
//    핸들 Release 시 HUD 전체 숨김
//    → TankDriver.onDriveStarted / onDriveStopped UnityEvent에
//      이 컴포넌트의 Show() / Hide()를 연결한다.
// ============================================================

using IronSarcophagus.Tank;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace IronSarcophagus.Tank.UI
{
    /// <summary>
    /// 운전수 HUD 컨트롤러 (로컬 전용 MonoBehaviour).
    ///
    /// 항목:
    ///   - 수평 나침반 (CompassController 위임)
    ///   - 속도 계기판 (수치 + Fill 게이지 + 전후진 표시)
    ///
    /// 의존 관계:
    ///   - TankDriver.CurrentSpeed / MaxSpeed → Update 폴링
    ///   - TankDriver.onDriveStarted → Show() 연결 (Inspector UnityEvent)
    ///   - TankDriver.onDriveStopped → Hide() 연결 (Inspector UnityEvent)
    ///   - CompassController → 활성화 여부만 제어
    /// </summary>
    public class DriverHUDController : MonoBehaviour
    {
        // ─────────────────────────────────────────────────────────
        // Inspector
        // ─────────────────────────────────────────────────────────

        [Header("참조 (References)")]
        [Tooltip("TankDriver 컴포넌트")]
        [SerializeField] private TankDriver _tankDriver;
        [Tooltip("CompassController 컴포넌트 (Heading Tf = 전차 차체 Transform)")]
        [SerializeField] private CompassController _compass;

        // ─── 속도 계기판 ──────────────────────────────────────────

        [Header("속도 계기판 (Speed Gauge)")]
        [Tooltip("속도 수치 텍스트 (예: '42 km/h')")]
        [SerializeField] private TMP_Text _speedText;
        [Tooltip("속도 슬라이더 — Min=0, Max=1, Interactable=false, Handle 비활성")]
        [SerializeField] private Slider _speedSlider;
        [Tooltip("전후진 방향 텍스트 ('FWD' / 'REV')")]
        [SerializeField] private TMP_Text _directionText;

        [Header("속도 단위")]
        [Tooltip("속도 변환 계수 (3.6 = m/s → km/h / 1 = m/s 그대로)")]
        [SerializeField] private float _speedUnit = 3.6f;

        // ─── 색상 ──────────────────────────────────────────────

        [Header("색상 (Colors)")]
        [SerializeField] private Color _colorForward = new Color(0.2f, 0.85f, 0.2f); // 녹
        [SerializeField] private Color _colorReverse = new Color(1f, 0.75f, 0f);     // 황

        // ─────────────────────────────────────────────────────────
        // 생애주기
        // ─────────────────────────────────────────────────────────

        private void Start()
        {
            // 핸들 Grab/Release로 표시 여부가 결정되므로 초기엔 숨김
            gameObject.SetActive(false);
        }

        private void Update()
        {
            UpdateSpeedGauge();
        }

        // ─────────────────────────────────────────────────────────
        // 공개 API  (TankDriver.onDriveStarted / onDriveStopped 연결)
        // ─────────────────────────────────────────────────────────

        /// <summary>핸들 Grab 시 HUD 표시. TankDriver.onDriveStarted에 연결.</summary>
        public void Show() => gameObject.SetActive(true);

        /// <summary>핸들 Release 시 HUD 숨김. TankDriver.onDriveStopped에 연결.</summary>
        public void Hide() => gameObject.SetActive(false);

        // ─────────────────────────────────────────────────────────
        // 속도 계기판
        // ─────────────────────────────────────────────────────────

        private void UpdateSpeedGauge()
        {
            if (_tankDriver == null) return;

            float raw     = _tankDriver.CurrentSpeed;           // m/s, 양수=전진 음수=후진
            float maxRaw  = Mathf.Max(_tankDriver.MaxSpeed, 0.01f);
            float display = Mathf.Abs(raw) * _speedUnit;        // 표시 속도 (km/h or m/s)
            bool  reverse = raw < -0.01f;

            // 속도 수치
            if (_speedText != null)
                _speedText.text = $"{display:F0}";

            // 속도 슬라이더
            if (_speedSlider != null)
                _speedSlider.value = Mathf.Clamp01(Mathf.Abs(raw) / maxRaw);

            // 전후진 표시
            if (_directionText != null)
            {
                _directionText.text  = reverse ? "REV" : "FWD";
                _directionText.color = reverse ? _colorReverse : _colorForward;
            }
        }
    }
}
