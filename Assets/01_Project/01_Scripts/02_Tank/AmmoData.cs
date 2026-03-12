using System;
using UnityEngine;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 탄종별 스펙 데이터.
    /// BallisticCalc (Gunner/JWT) 와 AmmoPackDispenser (Loader/LJY) 양쪽에서 공유한다.
    /// </summary>
    [Serializable]
    public class AmmoData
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
