// ============================================================
// HUDAlwaysOnTop — SharedHUD 항상 최상위 렌더링 컴포넌트
//
// [셋업]
// 1. SharedHUD Canvas 루트에 이 컴포넌트 추가
// 2. Inspector에서 UI_AlwaysOnTop 머티리얼 연결
//    (Assets/01_Project/03_Art/Shaders/UI_AlwaysOnTop.mat)
//
// [동작]
//   Awake 시 하위 모든 Graphic(Image 등) 에 AlwaysOnTop 머티리얼 적용.
//   TMP_Text는 자체 셰이더를 사용하므로 별도 처리 (TMPAlwaysOnTopMaterial).
//
// [주의]
//   TMP_Text에도 적용하려면 TMP 전용 "Distance Field Overlay" 셰이더 머티리얼을
//   TMPAlwaysOnTopMaterial 필드에 연결한다.
//   비워두면 TMP_Text는 기본 셰이더 유지 (가려질 수 있음).
// ============================================================

using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace IronSarcophagus.UI
{
    /// <summary>
    /// 하위 모든 Graphic / TMP_Text 에 AlwaysOnTop 머티리얼을 적용하여
    /// 3D 오브젝트에 가려지지 않고 항상 최상위에 렌더링되도록 한다.
    /// </summary>
    [DisallowMultipleComponent]
    public class HUDAlwaysOnTop : MonoBehaviour
    {
        [Tooltip("IronSarcophagus/UI/AlwaysOnTop 셰이더로 만든 머티리얼")]
        [SerializeField] private Material _alwaysOnTopMaterial;

        [Tooltip("TMP 전용 AlwaysOnTop 머티리얼 (비우면 TMP_Text는 기본 셰이더 유지)")]
        [SerializeField] private Material _tmpAlwaysOnTopMaterial;

        private void Awake()
        {
            Apply();
        }

        /// <summary>하위 모든 UI 컴포넌트에 AlwaysOnTop 머티리얼을 적용한다.</summary>
        public void Apply()
        {
            if (_alwaysOnTopMaterial == null)
            {
                Debug.LogWarning("[HUDAlwaysOnTop] _alwaysOnTopMaterial이 연결되지 않았습니다.");
                return;
            }

            // Image / RawImage 등 Graphic 컴포넌트 (TMP 제외)
            foreach (var graphic in GetComponentsInChildren<Graphic>(true))
            {
                if (graphic is TMP_Text) continue; // TMP는 아래에서 별도 처리
                graphic.material = _alwaysOnTopMaterial;
            }

            // TMP_Text — 전용 머티리얼이 있을 때만 적용
            if (_tmpAlwaysOnTopMaterial != null)
            {
                foreach (var tmp in GetComponentsInChildren<TMP_Text>(true))
                    tmp.fontMaterial = _tmpAlwaysOnTopMaterial;
            }
        }
    }
}
