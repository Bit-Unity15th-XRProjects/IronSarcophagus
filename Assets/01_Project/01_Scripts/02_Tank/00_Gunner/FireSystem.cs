using System.Collections;
using IronSarcophagus.Core;
using IronSarcophagus.Tank;
using UnityEngine;

namespace IronSarcophagus.Tank.Gunner
{
    /// <summary>
    /// 발사 판정 및 피해 적용 담당.
    ///
    /// 의존 관계:
    ///   - AimController  → OnFireRequested 구독, IsLoaded 읽기/쓰기
    ///   - BallisticCalc  → GetImpactPoint(), CalculateTimeOfFlight(), GetCurrentDamage()
    ///   - TankStatus     → TakeDamageRpc() 호출 (적 전차에 피해)
    ///   - LJY VFX/SFX   → 포구 화염·착탄 이펙트 재생 (이벤트로 전달)
    /// </summary>
    public class FireSystem : MonoBehaviour
    {
        [Header("참조")]
        [SerializeField] private AimController _aimController;
        [SerializeField] private BallisticCalc _ballisticCalc;
        [SerializeField] private BarrelLoader _barrelLoader;

        [Header("발사체 연출")]
        [SerializeField] private GameObject _projectilePrefab;  // 시각 전용 — 판정과 무관
        [SerializeField] private Transform _muzzleTransform;    // 포구 위치·방향

        [Header("VFX / SFX")]
        [SerializeField] private ParticleSystem _muzzleFlashVFX;

        // ─── 이벤트 ──────────────────────────────────────────────
        /// <summary>착탄 발생. 매개변수: 착탄 월드 위치. LJY VFX/SFX가 구독.</summary>
        public event System.Action<Vector3> OnImpact;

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

        // ─── 내부 ─────────────────────────────────────────────────

        private void HandleFireRequested()
        {
            if (!_aimController.IsLoaded) return;

            Vector3? impactPoint = _ballisticCalc.GetImpactPoint(
                _muzzleTransform.position,
                _muzzleTransform.forward);

            if (impactPoint == null) return;

            // 포구 화염 VFX
            // 아직 미구현
            //_muzzleFlashVFX?.Play();

            // 시각 발사체 연출, 타격 판정이랑 무관!!
            SpawnVisualProjectile(impactPoint.Value);

            // 장전 해제 — BarrelLoader가 AmmoPack.NotifyFired() + IsLoaded = false 처리
            _barrelLoader?.NotifyFired();

            // 비행 시간 후 피해 적용
            float tof = _ballisticCalc.CalculateTimeOfFlight(
                _muzzleTransform.position, impactPoint.Value);

            StartCoroutine(ApplyDamageAfterFlight(impactPoint.Value, tof));
        }

        private IEnumerator ApplyDamageAfterFlight(Vector3 impactPoint, float delay)
        {
            yield return new WaitForSeconds(delay);

            float damage = _ballisticCalc.GetCurrentDamage();

            // 착탄 지점에서 피격 대상 탐색
            // 우선순위 1: 적 유닛 (주 타겟)
            // 우선순위 2: 아군 전차 TankStatus (오사 or 적 전차 시나리오 대비)
            Collider[] hits = Physics.OverlapSphere(impactPoint, GameConst.Tank.ImpactDetectionRadius);
            foreach (var hit in hits)
            {
                if (hit.TryGetComponent<IDamageable>(out var enemy))
                {
                    enemy.TakeDamage(damage);
                    break;
                }
                if (hit.TryGetComponent<TankStatus>(out var tank))
                {
                    tank.TakeDamageServerRpc(damage, TankPart.Turret);
                    break;
                }
            }

            OnImpact?.Invoke(impactPoint);
        }

        private void SpawnVisualProjectile(Vector3 targetPos)
        {
            if(_projectilePrefab == null) return;

            GameObject projectile = Instantiate(
                _projectilePrefab,
                _muzzleTransform.position,
                Quaternion.LookRotation(targetPos - _muzzleTransform.position));
            
            if(projectile.TryGetComponent<Rigidbody>(out var rigid))
            {
                // 포구 방향으로 발사 + Rigidbody 중력(useGravity=true)이 포물선을 만들어 줍니다.
                rigid.linearVelocity = _muzzleTransform.forward * _ballisticCalc.GetCurrentMuzzleVelocity();
            }
        }
    }
}

