// ============================================================
// GunnerHUDController — 포수 HUD 전체 제어
//
// [씬 / 프리팹 셋업]
//
// 1. DisplayHUD_Gunner 프리팹의 최상위 오브젝트에 컴포넌트 추가
//
// 2. Inspector 연결
//    ┌─ Tank References ─────────────────────────────────────┐
//    │  Aim Controller  : 포수 AimController                 │
//    │  Barrel Loader   : BarrelLoader 컴포넌트              │
//    │  Tank Body Tf    : 전차 차체(Hull) Transform          │
//    │  Turret Tf       : 포탑 Transform (Yaw 기준)          │
//    ├─ Crosshair ───────────────────────────────────────────┤
//    │  AimBar Left/Right/Up/Down : 4방향 Slider 연결        │
//    │  AimDot / AimDotBG         : 중앙 조준 이미지         │
//    │  Load Anim Duration        : 장전 채움 시간(초)       │
//    ├─ Compass ─────────────────────────────────────────────┤
//    │  Compass Controller : CompassController 컴포넌트      │
//    │                       (나침반 오브젝트에 별도 부착)    │
//    ├─ Ammo Info ───────────────────────────────────────────┤
//    │  Ammo Icon       : 탄종 아이콘 Image                  │
//    │  Ammo Count Text : "잔탄 / 총탄" TMP 텍스트           │
//    │  Ammo Icon Sprites[0]=APFSDS [1]=HEAT [2]=HE         │
//    └─ Tank Position Indicator ─────────────────────────────┘
//       Hull Indicator Tf : "Image - Body" RectTransform
//       (포탑 이미지는 고정, 차체 이미지만 상대 각도로 회전)
//
//       ※ 미니맵은 SharedHUDController로 통합됨
//
// [Tag 등록]  Unity > Edit > Project Settings > Tags and Layers 에서
//   Enemy_Infantry / Enemy_LightVehicle / Enemy_Tank 세 태그를 추가하고
//   각 적 프리팹에 설정해야 미니맵에 표시됩니다.
//
// [조준선 상태]
//   미장전 : _colorUnloaded (Inspector), fill = 0, AimDot OFF
//   장전중 : _colorLoading  (Inspector), fill 0 → 1 (loadAnimDuration 초), AimDot ON
//   장전완 : _colorLoaded   (Inspector), fill = 1, AimDot ON
// ============================================================

using IronSarcophagus.Core;
using IronSarcophagus.Tank.Gunner;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace IronSarcophagus.Tank.UI
{
    /// <summary>
    /// 포수 HUD 전체 제어 (로컬 전용 MonoBehaviour).
    /// NetworkBehaviour가 아니므로 Owner 판단은 부모 컴포넌트에서 활성/비활성으로 처리합니다.
    /// </summary>
    public class GunnerHUDController : MonoBehaviour
    {
        // ─────────────────────────────────────────────────────────
        // Inspector
        // ─────────────────────────────────────────────────────────

        [Header("Tank References")]
        [SerializeField] private AimController  _aimController;
        [SerializeField] private BarrelLoader   _barrelLoader;
        [Tooltip("전차 차체(Hull) Transform — 차체 방향 기준")]
        [SerializeField] private Transform      _tankBodyTf;
        [Tooltip("포탑 Transform — 나침반·인디케이터 기준")]
        [SerializeField] private Transform      _turretTf;
        [Tooltip("포신 앙각 표시 TMP 텍스트")]
        [SerializeField] private TextMeshProUGUI _barrelAngleText;

        [Header("Crosshair")]
        [SerializeField] private Slider    _aimBarLeft;
        [SerializeField] private Slider    _aimBarRight;
        [SerializeField] private Slider    _aimBarUp;
        [SerializeField] private Slider    _aimBarDown;
        [SerializeField] private Image     _aimDot;
        [SerializeField] private Image     _aimDotBG;
        [Tooltip("조준선 보조선 부모 오브젝트 — 자식 Image 전체에 장전 상태 색상 적용")]
        [SerializeField] private Transform _guideLines;
        [Tooltip("미장전 → 장전완료 슬라이더 채움 시간(초)")]
        [SerializeField] private float     _loadAnimDuration = 2f;
        [Tooltip("미장전 상태 색상")]
        [SerializeField] private Color     _colorUnloaded    = new Color(0f, 0f, 0f, 0.2f);
        [Tooltip("장전 중 색상")]
        [SerializeField] private Color     _colorLoading     = new Color(1f, 0.5f, 0f);
        [Tooltip("장전 완료 색상")]
        [SerializeField] private Color     _colorLoaded      = Color.green;

        [Header("Compass")]
        [Tooltip("나침반 전담 컴포넌트 — 나침반 오브젝트에 별도 부착 후 연결")]
        [SerializeField] private CompassController _compassController;

        [Header("Ammo Info")]
        [SerializeField] private Image           _ammoIcon;
        [SerializeField] private TextMeshProUGUI _ammoCountText;
        [Tooltip("AmmoType 순서와 동일: [0]=APFSDS  [1]=HEAT  [2]=HE")]
        [SerializeField] private Sprite[]        _ammoIconSprites;

        [Header("Tank Position Indicator")]
        [Tooltip("차체(Body) 이미지 RectTransform — 포탑 기준 상대 각도로 회전 (포탑 이미지는 항상 고정)")]
        [SerializeField] private RectTransform _hullIndicatorTf;

        [Header("Sensitivity & Zoom")]
        [Tooltip("현재 민감도 배율을 표시할 TMP 텍스트")]
        [SerializeField] private TextMeshProUGUI _sensitivityText;
        [Tooltip("현재 줌 배율을 표시할 TMP 텍스트")]
        [SerializeField] private TextMeshProUGUI _zoomText;


        // ─────────────────────────────────────────────────────────
        // 내부 상태
        // ─────────────────────────────────────────────────────────
        private bool  _prevIsLoaded;
        private float _loadAnimProgress;
        private bool  _isAnimating;

        private Image[] _guideLineImages;


        // ─────────────────────────────────────────────────────────
        // Unity Lifecycle
        // ─────────────────────────────────────────────────────────
        private void Start()
        {
            if (_guideLines != null)
                _guideLineImages = _guideLines.GetComponentsInChildren<Image>();

            SetCrosshairState(0f, _colorUnloaded);
            _prevIsLoaded = false;

            if (_aimController != null)
            {
                _aimController.OnSensitivityChanged += RefreshSensitivityText;
                _aimController.OnZoomChanged        += RefreshZoomText;
                RefreshSensitivityText(_aimController.CurrentSensitivity);
                RefreshZoomText(_aimController.CurrentZoom);
            }
        }

        private void OnDestroy()
        {
            if (_aimController != null)
            {
                _aimController.OnSensitivityChanged -= RefreshSensitivityText;
                _aimController.OnZoomChanged        -= RefreshZoomText;
            }
        }

        private void Update()
        {
            UpdateCrosshair();
            UpdateTankIndicator();
            UpdateAmmoInfo();
            UpdateBarrelAngle();
        }

        // ─────────────────────────────────────────────────────────
        // 1. 조준선 (AimBar)
        // ─────────────────────────────────────────────────────────

        private void UpdateCrosshair()
        {
            bool isLoaded = _aimController != null && _aimController.IsLoaded;

            if (isLoaded && !_prevIsLoaded)
            {
                // 미장전 → 장전 시작: 채움 애니메이션 개시
                _isAnimating      = true;
                _loadAnimProgress = 0f;
            }
            else if (!isLoaded && _prevIsLoaded)
            {
                // 발사 또는 취소: 즉시 초기화
                _isAnimating = false;
                SetCrosshairState(0f, _colorUnloaded);
            }

            if (_isAnimating)
            {
                _loadAnimProgress += Time.deltaTime / Mathf.Max(_loadAnimDuration, 0.01f);

                if (_loadAnimProgress >= 1f)
                {
                    _loadAnimProgress = 1f;
                    _isAnimating      = false;
                    SetCrosshairState(1f, _colorLoaded);
                }
                else
                {
                    SetCrosshairState(_loadAnimProgress, _colorLoading);
                }
            }

            _prevIsLoaded = isLoaded;
        }

        private void SetCrosshairState(float fill, Color color)
        {
            SetSlider(_aimBarLeft,  fill, color);
            SetSlider(_aimBarRight, fill, color);
            SetSlider(_aimBarUp,    fill, color);
            SetSlider(_aimBarDown,  fill, color);

            // GuideLInes: 미장전 → _colorUnloaded / 장전 중·완료 → fill 색상
            if (_guideLineImages != null)
                foreach (var img in _guideLineImages)
                    if (img != null) img.color = color;

            // AimDot: 장전 시작 시 켜고, 미장전 시 끔
            bool dotActive = fill > 0f;
            if (_aimDot   != null) _aimDot.enabled   = dotActive;
            if (_aimDotBG != null) _aimDotBG.enabled = dotActive;

            // 포신 앙각 텍스트 색상
            if (_barrelAngleText != null) _barrelAngleText.color = color;
        }

        private static void SetSlider(Slider slider, float fill, Color color)
        {
            if (slider == null) return;
            slider.value = fill;
            var fillImg = slider.fillRect?.GetComponent<Image>();
            if (fillImg != null) fillImg.color = color;
        }

        // ─────────────────────────────────────────────────────────
        // 2. 포신 앙각 표시
        // ─────────────────────────────────────────────────────────

        private void UpdateBarrelAngle()
        {
            if (_barrelAngleText == null || _aimController == null) return;
            _barrelAngleText.text = $"{-_aimController.CurrentPitch:F0}°";
        }

        // ─────────────────────────────────────────────────────────
        // 3. 차체/포탑 방향 인디케이터
        //    포탑 이미지는 UI에서 항상 위(고정), 차체 이미지만 상대 각도로 회전
        // ─────────────────────────────────────────────────────────

        private void UpdateTankIndicator()
        {
            if (_hullIndicatorTf == null) return;

            // relYaw: 차체 기준 포탑 수평 각도 (양수 = 포탑이 차체 우측으로 회전)
            float relYaw = _aimController != null
                ? _aimController.CurrentYaw
                : (_tankBodyTf != null && _turretTf != null
                    ? Mathf.DeltaAngle(_tankBodyTf.eulerAngles.y, _turretTf.eulerAngles.y)
                    : 0f);

            // 포탑 이미지는 항상 위(고정), 차체 이미지가 반대 방향으로 회전
            // 포탑이 우측 +30° → 차체는 포탑 기준 좌측 → UI에서 +30° (반시계)
            _hullIndicatorTf.localRotation = Quaternion.Euler(0f, 0f, relYaw);
        }

        // ─────────────────────────────────────────────────────────
        // 3. 탄약 정보 (Ammo Info)
        // ─────────────────────────────────────────────────────────

        private void RefreshSensitivityText(float sensitivity)
        {
            if (_sensitivityText != null)
                _sensitivityText.text = $"SENS x{sensitivity:F2}";
        }

        private void RefreshZoomText(float zoom)
        {
            if (_zoomText != null)
                _zoomText.text = $"x{(int)zoom}";
        }

        private void UpdateAmmoInfo()
        {
            if (_barrelLoader == null) return;

            int rounds = _barrelLoader.CurrentAmmoRounds;
            int total  = _barrelLoader.TotalAmmoRounds;

            if (_ammoCountText != null)
                _ammoCountText.text = $"{rounds} / {total}";

            if (_ammoIcon != null)
            {
                bool hasAmmo = rounds > 0;
                _ammoIcon.enabled = hasAmmo;

                if (hasAmmo && _ammoIconSprites != null)
                {
                    int idx = (int)_barrelLoader.CurrentAmmoType;
                    _ammoIcon.sprite = idx >= 0 && idx < _ammoIconSprites.Length
                        ? _ammoIconSprites[idx]
                        : null;
                }
            }
        }

    }
}
