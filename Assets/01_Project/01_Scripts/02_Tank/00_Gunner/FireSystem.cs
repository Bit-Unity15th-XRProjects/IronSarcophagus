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
        [Tooltip("포구 화염 VFX (순간 점화 — Stop Action: Destroy 또는 루프 없음 권장)")]
        [SerializeField] private ParticleSystem _muzzleFlashVFX;
        [Tooltip("포신 연기 VFX (발사 후 잔연 — 루프 On, 발사 시 Play 후 수 초 뒤 Stop).\n" +
                 "포구 Transform 하위에 배치하면 포신 회전을 자동으로 따라갑니다.")]
        [SerializeField] private ParticleSystem _muzzleSmokeVFX;
        [Tooltip("포신 연기가 사라지는 데 걸리는 시간 (초). 실제 연기 잔류 시간.")]
        [SerializeField] private float _smokeFadeTime = 4f;

        [Header("스플래시 차폐")]
        [Tooltip("스플래시 Linecast가 막힐 레이어. 전차 차체·부위 콜라이더 레이어를 포함.")]
        [SerializeField] private LayerMask _splashOcclusionMask;

        // ─── 이벤트 ──────────────────────────────────────────────
        /// <summary>착탄 발생. 매개변수: 착탄 DamageInfo (위치·탄종·스플래시 반경 포함). ImpactVFXHandler가 구독.</summary>
        public event System.Action<DamageInfo> OnImpact;

        // ─── 연기 VFX 코루틴 추적 ────────────────────────────────
        private Coroutine _stopSmokeCoroutine;

        /// <summary>포구 Transform. TankSoundController가 발사음 위치 계산에 사용.</summary>
        public Transform MuzzleTransform => _muzzleTransform;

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

            // 포신 연기 VFX — 연속 발사 시 타이머 리셋
            if (_muzzleSmokeVFX != null)
            {
                if (!_muzzleSmokeVFX.isPlaying) _muzzleSmokeVFX.Play();
                if (_stopSmokeCoroutine != null) StopCoroutine(_stopSmokeCoroutine);
                _stopSmokeCoroutine = StartCoroutine(StopSmokeAfterDelay(_smokeFadeTime));
            }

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
                Instigator    = GetComponentInParent<IDamageable>(),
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

        // ─── 연기 VFX 타이머 ─────────────────────────────────────

        private System.Collections.IEnumerator StopSmokeAfterDelay(float delay)
        {
            yield return new UnityEngine.WaitForSeconds(delay);
            _muzzleSmokeVFX?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            _stopSmokeCoroutine = null;
        }
    }
}
