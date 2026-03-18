namespace IronSarcophagus.Core
{
    /// <summary>
    /// 피해를 받을 수 있는 모든 오브젝트의 공통 인터페이스.
    /// DamageInfo에는 각도·관통력·탄종·착탄 부위 등 피해 계산에 필요한 모든 데이터가 담긴다.
    ///
    /// 구현체:
    ///   - EnemyBase (기본 — BaseDamage만 사용, 각도 무시)
    ///   - EnemyTank (각도 기반 관통 판정 + 유폭)
    ///   - TankStatus (각도 보정 + 부위별 HP 차감)
    /// </summary>
    public interface IDamageable
    {
        void TakeDamage(DamageInfo info);
    }
}
