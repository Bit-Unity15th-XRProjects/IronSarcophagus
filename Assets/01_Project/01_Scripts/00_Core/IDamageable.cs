namespace IronSarcophagus.Core
{
    /// <summary>
    /// 피해를 받을 수 있는 모든 오브젝트의 공통 인터페이스.
    ///
    /// 현재: float 단순 데미지만 지원.
    /// TODO: DamageInfo 구조체 도입 후 TakeDamage(DamageInfo) 오버로드 추가 예정.
    ///       (각도 기반 관통 판정, 부위 피격, 유폭 등)
    /// </summary>
    public interface IDamageable
    {
        void TakeDamage(float amount);
    }
}
