using System.Collections;
using IronSarcophagus.Core;
using IronSarcophagus.Tank;
using UnityEngine;

namespace IronSarcophagus.Tank.Gunner
{
    /// <summary>
    /// 발사 판정 및 피해 적용 담당.
    ///
    /// 피격 흐름:
    ///   1. TryGetImpactData() → 착탄 지점 + 피격면 법선
    ///   2. 비행 시간 대기
    ///   3. 직격 탐색 (ImpactDetectionRadius) → 가장 가까운 IDamageable → 전체 DamageInfo 전달
    ///   4. 스플래시 탐색 (BlastRadius) → 직격 제외한 IDamageable → 거리 감쇠 데미지
    ///
    /// 모든 탄종은 BlastRadius를 가진다 (APFSDS는 작게, HE는 크게).
    /// BlastRadius = 0이면 직격만 적용.
    ///
    /// 에디터 디버그:
    ///   착탄 시 씬뷰에 스플래시 범위(주황), 직격 반경(빨강) 구체를 2초간 표시.
    /// </summary>
    public class FireSystem : MonoBehaviour
    {
        [Header("참조")]
        [SerializeField] private AimController _aimController;
        [SerializeField] private BallisticCalc _ballisticCalc;

        [Header("발사체 연출")]
        [SerializeField] private ProjectileType _projectileType = ProjectileType.PlayerShell;
        [SerializeField] private Transform      _muzzleTransform; // 포구 위치·방향

        [Header("VFX / SFX")]
        [SerializeField] private ParticleSystem _muzzleFlashVFX;

        [Header("스플래시 차폐")]
        [Tooltip("스플래시 Linecast가 막힐 레이어. 전차 차체·부위 콜라이더 레이어를 포함.")]
        [SerializeField] private LayerMask _splashOcclusionMask;

        // ─── 이벤트 ──────────────────────────────────────────────
        /// <summary>착탄 발생. 매개변수: 착탄 DamageInfo (위치·탄종·스플래시 반경 포함). ImpactVFXHandler가 구독.</summary>
        public event System.Action<DamageInfo> OnImpact;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void OnEnable()
        {
            if (_aimController != null)
                _aimController.OnFireRequested += HandleFireRequested;
        }

        private void OnDisable()
        {
            if (_aimController != null)
                _aimController.OnFireRequested -= HandleFireRequested;
        }

        // ─── 발사 처리 ────────────────────────────────────────────

        private void HandleFireRequested()
        {
            if (!_aimController.IsLoaded)
            {
#if UNITY_EDITOR
                Debug.Log("[FireSystem] 발사 요청 — 미장전 상태로 무시됨");
#endif
                return;
            }

            // 포구 화염 VFX
            _muzzleFlashVFX?.Play();

            SpawnVisualProjectile();

            // 착탄 지점이 없으면 (허공 발사) 연출만 하고 판정 없음
            if (!_ballisticCalc.TryGetImpactData(
                    _muzzleTransform.position,
                    _muzzleTransform.forward,
                    out Vector3 impactPoint,
                    out Vector3 hitNormal))
            {
#if UNITY_EDITOR
                Debug.Log("[FireSystem] TryGetImpactData 실패 — 착탄 지점 없음 (허공)");
#endif
                return;
            }
#if UNITY_EDITOR
            Debug.Log($"[FireSystem] 착탄 지점: {impactPoint}");
#endif

            float tof = _ballisticCalc.CalculateTimeOfFlight(
                _muzzleTransform.position, impactPoint);

            var info = new DamageInfo
            {
                BaseDamage    = _ballisticCalc.GetCurrentDamage(),
                PenetrationMm = _ballisticCalc.GetCurrentPenetrationMm(),
                BlastRadius   = _ballisticCalc.GetCurrentBlastRadius(),
                AmmoType      = _ballisticCalc.GetCurrentAmmoType(),
                HitPoint      = impactPoint,
                HitNormal     = hitNormal,
                ProjectileDir = (impactPoint - _muzzleTransform.position).normalized,
            };

            StartCoroutine(ApplyDamageAfterFlight(info, tof));
        }

        // ─── 피격 판정 ────────────────────────────────────────────

        private IEnumerator ApplyDamageAfterFlight(DamageInfo info, float delay)
        {
            yield return new WaitForSeconds(delay);

            SplashDamageUtils.Apply(info, _splashOcclusionMask);
            OnImpact?.Invoke(info);
        }

        // ─── 시각 발사체 ─────────────────────────────────────────

        private void SpawnVisualProjectile()
        {
            ProjectilePoolManager.Instance?.Get(
                _projectileType,
                _muzzleTransform.position,
                _muzzleTransform.rotation,
                _muzzleTransform.forward * _ballisticCalc.GetCurrentMuzzleVelocity());
        }

    }
}
