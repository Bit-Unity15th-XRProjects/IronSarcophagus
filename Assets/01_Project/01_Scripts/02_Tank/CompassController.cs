// ============================================================
// CompassController — 수평 나침반 UV 스크롤 컴포넌트
//
// [셋업]
//   1. 나침반 RawImage 오브젝트에 이 컴포넌트 추가
//   2. Inspector 연결
//      Camera Tf    : 방위 기준이 될 카메라 Transform
//                     포수 HUD → 포수 카메라 / 운전수 HUD → 운전수 카메라
//      Compass Image: 나침반 스트립 RawImage
//
// [텍스처 규격]
//   - N이 좌우 끝(UV=0 / UV=1)에 위치하는 seamless 가로 스트립
//   - Wrap Mode : Repeat
// ============================================================

using UnityEngine;
using UnityEngine.UI;

namespace IronSarcophagus.Tank
{
    public class CompassController : MonoBehaviour
    {
        [Tooltip("방위 기준 카메라 Transform\n포수 HUD → 포수 카메라 / 운전수 HUD → 운전수 카메라")]
        [SerializeField] private Transform _cameraTf;

        [Tooltip("나침반 스트립 RawImage (Wrap Mode: Repeat)")]
        [SerializeField] private RawImage _compassImage;

        [Tooltip("화면에 표시할 각도 범위 (도)\n예) 90° 입력 시 좌우 ±45° 표시")]
        [SerializeField, Range(30f, 360f)] private float _visibleDegrees = 90f;

        /// <summary>현재 방위각 (0~360, 북=0)</summary>
        public float Heading { get; private set; }

        /// <summary>방위 기준 카메라를 런타임에 설정한다. LocalHUDManager에서 호출.</summary>
        public void SetCamera(Transform cameraTf) => _cameraTf = cameraTf;

        private void Start()
        {
            if (_compassImage == null) return;
            Rect uv = _compassImage.uvRect;
            uv.width = _visibleDegrees / 360f;
            _compassImage.uvRect = uv;
        }

        private void Update()
        {
            if (_cameraTf == null || _compassImage == null) return;

            Heading = (_cameraTf.eulerAngles.y % 360f + 360f) % 360f;

            Rect uv = _compassImage.uvRect;
            uv.x = Heading / 360f - uv.width * 0.5f;
            _compassImage.uvRect = uv;
        }
    }
}
