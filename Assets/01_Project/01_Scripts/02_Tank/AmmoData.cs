using IronSarcophagus.Core;
using UnityEngine;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 탄종별 스펙 데이터 (ScriptableObject).
    /// Assets 메뉴 > Create > IronSarcophagus > AmmoData 로 에셋 생성 후
    /// AmmoPack 프리팹 인스펙터에서 드래그해서 연결합니다.
    ///
    /// AmmoType 열거형은 Core.AmmoType으로 이동됨.
    /// </summary>
    [CreateAssetMenu(menuName = "IronSarcophagus/AmmoData", fileName = "AmmoData_New")]
    public class AmmoData : ScriptableObject
    {
        public AmmoType Type;
        public float MuzzleVelocity;    // 포구 속도 (m/s)
        public float Damage;
        public float BlastRadius;       // 0이면 점 피해(APFSDS), 양수면 범위 폭발(HE/HEAT)
        public float PenetrationMm;     // 관통력 (mm)
    }
}
