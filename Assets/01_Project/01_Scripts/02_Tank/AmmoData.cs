using UnityEngine;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 탄종별 스펙 데이터 (ScriptableObject).
    /// Assets 메뉴 > Create > IronSarcophagus > AmmoData 로 에셋 생성 후
    /// AmmoPack 프리팹 인스펙터에서 드래그해서 연결합니다.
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

    public enum AmmoType
    {
        APFSDS, // 고탄속, 직선 탄도, 단일 타겟 관통력 최상
        HEAT,   // 중탄속, 거리 무관 관통력, 피격 시 메탈제트 발생
        HE,     // 저탄속, 곡사 탄도, 피격 지점 주변 스플래시 데미지 (OverlapSphere)
    }
}
