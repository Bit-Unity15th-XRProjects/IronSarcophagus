using IronSarcophagus.Core;
using UnityEngine;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 스플래시 데미지 공통 유틸리티.
    /// FireSystem(플레이어 발사) 과 EnemyProjectile(적 발사) 양쪽에서 사용한다.
    ///
    /// 처리 순서:
    ///   1. 직격 (ImpactDetectionRadius 이내, 가장 가까운 IDamageable) → 전체 DamageInfo 전달
    ///   2. 스플래시 (BlastRadius 이내, 직격 제외) → 거리 감쇠 + 차폐 Linecast
    ///
    /// 차폐 (Occlusion):
    ///   착탄 지점 → 대상 콜라이더 사이에 occlusionMask 레이어가 있으면 스플래시 차단.
    ///   착탄 표면 자기 자신에 즉시 Hit되는 현상을 막기 위해 HitNormal 방향으로 0.05m 오프셋 적용.
    /// </summary>
    public static class SplashDamageUtils
    {
        /// <summary>
        /// 착탄 지점 기준으로 직격 + 스플래시 데미지를 적용한다.
        /// </summary>
        /// <param name="info">착탄 DamageInfo (HitPoint, HitNormal, BlastRadius 등 포함)</param>
        /// <param name="occlusionMask">스플래시 차폐 레이어마스크 (TankGeometry 등)</param>
        public static void Apply(DamageInfo info, LayerMask occlusionMask)
        {
            float searchRadius = Mathf.Max(info.BlastRadius, GameConst.Tank.ImpactDetectionRadius);
            Collider[] hits    = Physics.OverlapSphere(info.HitPoint, searchRadius);

            var damaged = new System.Collections.Generic.HashSet<IDamageable>();

            // ── 1단계: 직격 ─────────────────────────────────────
            IDamageable directTarget = null;
            TankPart    directPart   = TankPart.None;
            float       closestDist  = float.MaxValue;

            foreach (var col in hits)
            {
                float dist = Vector3.Distance(info.HitPoint, col.ClosestPoint(info.HitPoint));
                if (dist > GameConst.Tank.ImpactDetectionRadius) continue;

                var d = col.GetComponentInParent<IDamageable>();
                if (d == null || d == info.Instigator) continue;

                if (dist < closestDist)
                {
                    closestDist  = dist;
                    directTarget = d;
                    directPart   = col.TryGetComponent<TankPartCollider>(out var pc)
                        ? pc.Part : TankPart.None;
                }
            }

            if (directTarget != null)
            {
                info.HitPart = directPart;
#if UNITY_EDITOR
                Debug.Log($"[SplashDamage] 직격 대상: {(directTarget as UnityEngine.Component)?.name} / 부위: {directPart} / 데미지: {info.BaseDamage}");
#endif
                directTarget.TakeDamage(info);
                damaged.Add(directTarget);
            }
#if UNITY_EDITOR
            else
            {
                Debug.Log($"[SplashDamage] 직격 대상 없음 — OverlapSphere 내 IDamageable 탐색 실패 (착탄: {info.HitPoint})");
            }
#endif

            // ── 2단계: 스플래시 ──────────────────────────────────
            if (info.BlastRadius <= 0f) return;

            Vector3 occlusionOrigin = info.HitPoint + info.HitNormal * 0.05f;

            foreach (var col in hits)
            {
                var d = col.GetComponentInParent<IDamageable>();
                if (d == null || d == info.Instigator || damaged.Contains(d)) continue;

                Vector3 targetPos = col.ClosestPoint(info.HitPoint);
                float   dist      = Vector3.Distance(info.HitPoint, targetPos);
                if (dist > info.BlastRadius) continue;

                // 차폐 체크 — 중간에 형상이 있으면 스플래시 차단
                if (Physics.Linecast(occlusionOrigin, targetPos, occlusionMask))
                    continue;

                float falloff    = Mathf.Clamp01(1f - dist / info.BlastRadius);
                var   splashInfo = new DamageInfo
                {
                    BaseDamage    = info.BaseDamage * falloff,
                    PenetrationMm = 0f,
                    BlastRadius   = 0f,
                    AmmoType      = info.AmmoType,
                    HitPoint      = info.HitPoint,
                    HitNormal     = (col.transform.position - info.HitPoint).normalized,
                    ProjectileDir = info.ProjectileDir,
                    HitPart       = TankPart.None,
                };

                d.TakeDamage(splashInfo);
                damaged.Add(d);
            }

#if UNITY_EDITOR
            DebugDraw(info);
#endif
        }

#if UNITY_EDITOR
        private static void DebugDraw(DamageInfo info)
        {
            if (info.BlastRadius > 0f)
                DrawSphere(info.HitPoint, info.BlastRadius, new Color(1f, 0.45f, 0f), 2f);

            DrawSphere(info.HitPoint, GameConst.Tank.ImpactDetectionRadius, Color.red, 2f);
        }

        private static void DrawSphere(Vector3 center, float radius, Color color, float duration)
        {
            const int segments = 24;
            for (int i = 0; i < segments; i++)
            {
                float a1 = (i       / (float)segments) * Mathf.PI * 2f;
                float a2 = ((i + 1) / (float)segments) * Mathf.PI * 2f;
                float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);
                float c2 = Mathf.Cos(a2), s2 = Mathf.Sin(a2);

                Debug.DrawLine(center + new Vector3(c1, 0f, s1) * radius,
                               center + new Vector3(c2, 0f, s2) * radius, color, duration);
                Debug.DrawLine(center + new Vector3(c1, s1, 0f) * radius,
                               center + new Vector3(c2, s2, 0f) * radius, color, duration);
                Debug.DrawLine(center + new Vector3(0f, c1, s1) * radius,
                               center + new Vector3(0f, c2, s2) * radius, color, duration);
            }
        }
#endif
    }
}
