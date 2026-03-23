using UnityEngine;
using UnityEngine.UI;

namespace IronSarcophagus.UI
{
    /// <summary>
    /// RawImage(나침반 스트립 등) 좌우 끝을 알파 페이드로 처리합니다.
    /// UV 스크롤 중에도 항상 RawImage 화면 끝 기준으로 페이드가 유지됩니다.
    ///
    /// [셋업]
    ///  1. 나침반 RawImage 오브젝트에 이 컴포넌트 추가
    ///  2. Fade Shader 필드에 "IronSarcophagus/UI/CompassFade" 셰이더 할당
    ///  3. Fade Width로 페이드 범위 조절 (0.12 = RawImage 너비의 12%)
    ///
    /// [주의] HorizontalEdgeFade 오버레이 Image는 더 이상 불필요합니다.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(RawImage))]
    public class RawImageEdgeFade : MonoBehaviour
    {
        [Header("Fade")]
        [Tooltip("UI_CompassFade 셰이더를 할당하세요")]
        [SerializeField] private Shader _fadeShader;

        [Tooltip("완전 투명 영역 — 엣지에서 이 비율까지 alpha=0 고정 (0 = 없음, 0.5 = 절반)")]
        [SerializeField, Range(0f, 0.5f)] private float _edgeOffset = 0.05f;

        [Tooltip("투명→불투명 전환 너비 — offset 이후 부드럽게 채워지는 구간")]
        [SerializeField, Range(0f, 0.9f)] private float _fadeWidth = 0.12f;

        // ─────────────────────────────────────────────────────────
        private static readonly int PropEdgeOffset = Shader.PropertyToID("_EdgeOffset");
        private static readonly int PropFadeWidth  = Shader.PropertyToID("_FadeWidth");
        private static readonly int PropUVOffsetX  = Shader.PropertyToID("_UVOffsetX");
        private static readonly int PropUVWidth    = Shader.PropertyToID("_UVWidth");

        private RawImage _rawImage;
        private Material _material;

        // ─────────────────────────────────────────────────────────

        private void Awake()   => Init();
        private void OnEnable() => Init();

        private void OnValidate()
        {
            Init();
            SyncParams();
        }

        private void Update() => SyncParams();

        private void OnDisable()
        {
            if (_rawImage != null)
                _rawImage.material = null;
            DestroyMaterial();
        }

        private void OnDestroy() => DestroyMaterial();

        // ─────────────────────────────────────────────────────────

        private void Init()
        {
            if (_fadeShader == null) return;

            _rawImage = GetComponent<RawImage>();

            if (_material == null)
            {
                _material            = new Material(_fadeShader);
                _material.hideFlags  = HideFlags.HideAndDontSave;
            }

            _rawImage.material = _material;
            SyncParams();
        }

        /// <summary>매 프레임 UV 스크롤 위치와 페이드 너비를 셰이더에 반영합니다.</summary>
        private void SyncParams()
        {
            if (_material == null || _rawImage == null) return;

            Rect uv = _rawImage.uvRect;
            _material.SetFloat(PropUVOffsetX,  uv.x);
            _material.SetFloat(PropUVWidth,    uv.width);
            _material.SetFloat(PropEdgeOffset, _edgeOffset);
            _material.SetFloat(PropFadeWidth,  _fadeWidth);
        }

        private void DestroyMaterial()
        {
            if (_material == null) return;
            if (Application.isPlaying)
                Destroy(_material);
            else
                DestroyImmediate(_material);
            _material = null;
        }
    }
}
