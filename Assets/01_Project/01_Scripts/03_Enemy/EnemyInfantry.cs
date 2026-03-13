using System;
using System.Collections;
using UnityEngine;
using IronSarcophagus.Tank;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// 적 보병 유닛.
    ///
    /// [Rifleman] 소총병
    ///   - 전차에 근접 → 틱 데미지 + 수리 방해 이벤트 발행
    ///   - BreakdownFlags.Track 부위 고장 유발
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

        /// <summary>소총병이 수리를 방해할 때 발행. LJY RepairInteraction이 구독.</summary>
        public event Action OnRepairBlocked;

        private enum State { Moving, Attacking, Dead }
        private State _state = State.Moving;
        private float _attackTimer;

        protected override void OnServerSpawn()
        {
            StartCoroutine(AILoop());
        }

        private IEnumerator AILoop()
        {
            while (!IsDead)
            {
                if (_target == null) { yield return null; continue; }

                float dist = Vector3.Distance(transform.position, _target.position);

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
                tank.TakeDamageServerRpc(_attackDamage, BreakdownFlags.Track);

            OnRepairBlocked?.Invoke();
        }

        private void AntiTankAttack()
        {
            Vector3 muzzlePos = transform.position + Vector3.up * 1.5f;
            Vector3 rawDir    = (_target.position - muzzlePos).normalized;
            Vector3 fireDir   = ApplySpread(rawDir, _accuracy, _maxSpreadAngle);

            if (Physics.Raycast(muzzlePos, fireDir, out RaycastHit hit, 150f))
            {
                if (hit.collider.TryGetComponent<TankStatus>(out var tank))
                    tank.TakeDamageServerRpc(_attackDamage);
            }
        }

        protected override void Die()
        {
            _state = State.Dead;
            base.Die();
        }
    }
}
