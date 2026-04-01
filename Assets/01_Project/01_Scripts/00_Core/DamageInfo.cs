using UnityEngine;

namespace IronSarcophagus.Core
{
    /// <summary>
    /// 피격 이벤트에 필요한 모든 데이터를 담은 구조체.
    ///
    /// 사용 흐름:
    ///   FireSystem / EnemyProjectile → DamageInfo 생성 → IDamageable.TakeDamage(info) 호출
    ///
    /// 각도 기반 관통 판정:
    ///   - HitAngleDeg : ProjectileDir과 HitNormal이 이루는 각도 (0 = 수직 피격, 90 = 접선)
    ///   - EffectivePenetrationMm : cos(angle) 비율을 적용한 유효 관통력
    ///   - 관통 성공 조건 : EffectivePenetrationMm >= 목표 장갑 두께 (또는 PenetrationMm == 0)
    /// </summary>
    public struct DamageInfo
    {
        /// <summary>기본 피해량 (관통 성공 시 적용).</summary>
        public float BaseDamage;

        /// <summary>관통력 (mm). 0이면 항상 관통으로 처리.</summary>
        public float PenetrationMm;

        /// <summary>폭발 반경 (m). 0이면 점 피해 (APFSDS 등).</summary>
        public float BlastRadius;

        /// <summary>탄종. 유폭 확률·스플래시 적용 여부 결정에 사용.</summary>
        public AmmoType AmmoType;

        /// <summary>착탄 세계 좌표.</summary>
        public Vector3 HitPoint;

        /// <summary>피격면 법선 (정규화). 각도 계산에 사용.</summary>
        public Vector3 HitNormal;

        /// <summary>투사체 이동 방향 (정규화). 각도 계산에 사용.</summary>
        public Vector3 ProjectileDir;

        /// <summary>피격된 전차 부위. TankPartCollider 탐색 결과를 FireSystem/EnemyProjectile이 채워 넣는다.</summary>
        public TankPart HitPart;

        /// <summary>
        /// 이 피해를 유발한 IDamageable (발사자).
        /// null이면 발사자 제외 없이 모두 피격 대상으로 취급한다.
        /// SplashDamageUtils가 자폭 방지에 사용한다.
        /// </summary>
        public IDamageable Instigator;

        // ─── 파생 계산 ───────────────────────────────────────────

        /// <summary>
        /// 피격각 (도). 0 = 수직 피격, 90 = 접선 피격.
        /// ProjectileDir이 Zero이면 0을 반환한다.
        /// </summary>
        public float HitAngleDeg =>
            ProjectileDir.sqrMagnitude > 0f
                ? Vector3.Angle(-ProjectileDir, HitNormal)
                : 0f;

        /// <summary>
        /// 각도 감쇠된 유효 관통력 (mm).
        /// cos(angle) 비율 적용 — 각도가 클수록 장갑면을 비스듬히 때려 관통력이 감소한다.
        /// </summary>
        public float EffectivePenetrationMm =>
            PenetrationMm * Mathf.Cos(HitAngleDeg * Mathf.Deg2Rad);
    }
}
