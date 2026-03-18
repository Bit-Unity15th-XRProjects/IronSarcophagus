using System;
using System.Collections;
using IronSarcophagus.Core;
using IronSarcophagus.Tank;
using UnityEngine;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// 적 보병 유닛.
    ///
    /// [Rifleman] 소총병
    ///   - 전차에 근접 → 틱 데미지 + 수리 방해 이벤트 발행
    ///   - TankPart.Track 부위 고장 유발
    ///
    /// [AntiTank] 대전차포병
    ///   - 사거리 내 정지 → 조준 딜레이 후 발사
    ///   - _accuracy + _maxSpreadAngle으로 명중률 조정
    ///
    /// Inspector 설정:
    ///   - Role          : Rifleman or AntiTank
    ///   - Attack Range  : Rifleman=3, AntiTank=40 권장
    ///   - Accuracy      : AntiTank=0.55 (중거리 기준)
    ///   - MaxSpreadAngle: 20도 권장 (accuracy=0일 때 최대 빗나감)
    /// </summary>
    public class EnemyInfantry : EnemyBase
    {
        public enum Role { Rifleman, AntiTank }

        [Header("역할")]
        [SerializeField] private Role _role = Role.Rifleman;

        [Header("공통 전투")]
        [SerializeField] private float _attackRange = 3f;
        [SerializeField] private float _attackDamage = 10f;
        [SerializeField] private float _attackCooldown = 2f;

        [Header("명중률 (AntiTank 전용)")]
        [Tooltip("0=항상 빗나감, 1=항상 명중")]
        [SerializeField, Range(0f, 1f)] private float _accuracy = 0.55f;
        [Tooltip("accuracy=0일 때 최대 빗나감 각도(도)")]
        [SerializeField] private float _maxSpreadAngle = 20f;

        [Header("투사체 (AntiTank 전용)")]
        [SerializeField] private ProjectileType _projectileType  = ProjectileType.EnemyATRocket;
        [Tooltip("발사 위치 Transform. 미설정 시 머리 위치 자동 계산")]
        [SerializeField] private Transform      _muzzlePoint;
        [Tooltip("투사체 속도 (m/s)")]
        [SerializeField] private float          _projectileSpeed = 60f;
        [Tooltip("Hitscan Raycast 대상 레이어 (플레이어 전차 등)")]
        [SerializeField] private LayerMask      _hitMask;

        /// <summary>소총병이 수리를 방해할 때 발행. LJY RepairInteraction이 구독.</summary>
        public event Action OnRepairBlocked;

        private enum State { Moving, Attacking, Dead }
        private State _state = State.Moving;
        private float _attackTimer;

        protected override void OnServerSpawn()
        {
            StartCoroutine(AILoop());
        }

        private void OnDrawGizmos()
        {
            // 공격 범위 (Rifleman=빨강, AntiTank=주황)
            Gizmos.color = _role == Role.Rifleman
                ? new Color(1f, 0.2f, 0.2f, 0.5f)
                : new Color(1f, 0.55f, 0f, 0.5f);
            Gizmos.DrawWireSphere(transform.position, _attackRange);

            // 타겟 방향선 (하늘색)
            if (_target != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(transform.position + Vector3.up, _target.position);
            }
        }

        private IEnumerator AILoop()
        {
            while (!IsDead)
            {
                if (_target == null) { yield return null; continue; }

                float dist = Vector3.Distance(transform.position, _target.position);

                // 씬뷰 런타임 시각화
                Debug.DrawLine(transform.position + Vector3.up, _target.position, Color.cyan);

                switch (_state)
                {
                    case State.Moving:
                        _agent.isStopped = false;
                        _agent.SetDestination(_target.position);
                        if (dist <= _attackRange)
                            _state = State.Attacking;
                        break;

                    case State.Attacking:
                        _agent.isStopped = true;
                        _attackTimer += Time.deltaTime;
                        if (_attackTimer >= _attackCooldown)
                        {
                            _attackTimer = 0f;
                            ExecuteAttack();
                        }
                        // 타겟이 사거리 밖으로 나가면 추적 재개
                        if (dist > _attackRange * 1.2f)
                            _state = State.Moving;
                        break;
                }

                yield return null;
            }
        }

        private void ExecuteAttack()
        {
            if (_target == null) return;

            switch (_role)
            {
                case Role.Rifleman:    RiflemanAttack();  break;
                case Role.AntiTank:    AntiTankAttack();  break;
            }
        }

        private void RiflemanAttack()
        {
            if (_target.TryGetComponent<TankStatus>(out var tank))
                tank.TakeDamageServerRpc(_attackDamage, TankPart.Track);

            OnRepairBlocked?.Invoke();
        }

        private void AntiTankAttack()
        {
            Vector3 muzzlePos = _muzzlePoint != null
                ? _muzzlePoint.position
                : transform.position + Vector3.up * GameConst.Enemy.MuzzleHeightOffset;

            Vector3 rawDir  = (_target.position + Vector3.up - muzzlePos).normalized;
            Vector3 fireDir = ApplySpread(rawDir, _accuracy, _maxSpreadAngle);

            // 연출 — 풀에서 투사체 생성
            ProjectilePoolManager.Instance?.Get(_projectileType, muzzlePos, Quaternion.LookRotation(fireDir), fireDir * _projectileSpeed);

            // 판정 — Hitscan
            if (!Physics.Raycast(muzzlePos, fireDir, out RaycastHit hit, _attackRange * 2f, _hitMask)) return;

            float tof  = Vector3.Distance(muzzlePos, hit.point) / _projectileSpeed;
            var   info = new DamageInfo
            {
                BaseDamage    = _attackDamage,
                HitPoint      = hit.point,
                HitNormal     = hit.normal,
                ProjectileDir = fireDir,
            };
            StartCoroutine(ApplyDamageAfterFlight(info, tof));
        }

        private IEnumerator ApplyDamageAfterFlight(DamageInfo info, float delay)
        {
            yield return new WaitForSeconds(delay);
            SplashDamageUtils.Apply(info, default);
        }

        protected override void Die()
        {
            _state = State.Dead;
            base.Die();
        }
    }
}
