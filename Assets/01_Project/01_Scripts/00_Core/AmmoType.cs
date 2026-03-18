namespace IronSarcophagus.Core
{
    /// <summary>
    /// 탄종 식별 열거형.
    /// AmmoData ScriptableObject와 DamageInfo 양쪽에서 사용되므로 Core에 정의한다.
    /// </summary>
    public enum AmmoType
    {
        APFSDS, // 고탄속, 직선 탄도, 단일 타겟 관통력 최상
        HEAT,   // 중탄속, 거리 무관 관통력, 피격 시 메탈제트 발생
        HE,     // 저탄속, 곡사 탄도, 피격 지점 주변 스플래시 데미지
    }
}
