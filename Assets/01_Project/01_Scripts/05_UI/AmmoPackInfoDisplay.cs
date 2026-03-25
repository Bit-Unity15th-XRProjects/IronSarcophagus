// ============================================================
// AmmoPackInfoDisplay — 탄 박스 프리팹에 부착하는 정보 표시 컴포넌트
//
// [셋업]
//   1. AmmoPackDispenser 프리팹 내 World Space Canvas에 TextMeshPro 배치
//   2. 이 컴포넌트를 Canvas 또는 텍스트 부모 오브젝트에 추가
//   3. Inspector 연결
//      Ammo Pack  : 같은 프리팹 루트의 AmmoPack 컴포넌트
//      Label Text : 정보를 표시할 TMP_Text
// ============================================================

using TMPro;
using UnityEngine;

namespace IronSarcophagus.UI
{
    public class AmmoPackInfoDisplay : MonoBehaviour
    {
        [SerializeField] private AmmoPack _ammoPack;
        [SerializeField] private TMP_Text _labelText;

        private void Start()
        {
            if (_ammoPack == null || _labelText == null) return;
            Refresh();
        }

        private void Refresh()
        {
            var data = _ammoPack.AmmoData;
            if (data == null)
            {
                _labelText.text = "—";
                return;
            }

            _labelText.text =
                $"{data.Type}\n" +
                $"PEN  {data.PenetrationMm} mm\n" +
                $"BLAST  {data.BlastRadius} m\n" +
                $"ROUNDS  {_ammoPack.TotalRounds}";
        }
    }
}
