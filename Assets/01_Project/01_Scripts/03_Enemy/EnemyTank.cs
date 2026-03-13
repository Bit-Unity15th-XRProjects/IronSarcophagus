using System.Collections;
using UnityEngine;
using IronSarcophagus.Tank;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// 적 전차 AI.
    ///
    /// 상태머신: Patrol → Detected → Aiming → Firing → Cooldown
    ///   Patrol   : _patrolPoints 순찰
    ///   Detected : 플레이어 전차가 _detectionRange 내 진입 → 추격
    ///   Aiming   : _attackRange 내 도착 → 포탑을 천천히 타겟 방향으로 회전 (_aimDuration초)
    ///   Firing   : 명중률 기반 포탄 발사 → TankStatus.TakeDamageServerRpc 호출
    ///   Cooldown : _fireCooldown초 대기 → Detected로 복귀
    ///
    /// 명중률 조정:
    ///   _accuracy (0~1) × _maxSpreadAngle(도) → ApplySpread()로 발사 방향에 퍼짐 적용
    ///   EnemyBase.ApplySpread() 사용 (공통 로직)
    ///
    /// Inspector 설정:
    ///   - Patrol Points     : 순찰 웨이포인트 배열 (없으면 제자리 대기)
    ///   - Detection Range   : 60 권장
    ///   - Attack Range      : 45 권장
    ///   - Aim Duration      : 2초 (낮을수록 빠르게 조준)
    ///   - Fire Cooldown     : 5초
    ///   - Accuracy          : 0.75 (0=항상 빗나감, 1=항상 명중)
    ///   - Max Spread Angle  : 10도 (accuracy=0일 때 최대 퍼짐각)
    ///   - Turret Transform  : 포탑 수평 회전 오브젝트
    ///   - Turret Rotate Speed : 45도/초 권장
    /// </summary>
    public class EnemyTank : EnemyBase
    {
        [Header("순찰")]
        [SerializeField] private Transform[] _patrolPoints;
        [SerializeField] private float _detectionRange = 60f;

        [Header("전투")]
        [SerializeField] private float _attackRange     = 45f;
        [SerializeField] private float _attackDamage    = 35f;
        [SerializeField] private float _aimDuration     = 2f;
        [SerializeField] private float _fireCooldown    = 5f;

        [Header("명중률")]
        [Tooltip("0=항상 빗나감, 1=항상 명중")]
        [SerializeField, Range(0f, 1f)] private float _accuracy       = 0.75f;
        [Tooltip("accuracy=0일 때 최대 빗나감 각도(도). 낮을수록 정밀한 적.")]
        [SerializeField] private float _maxSpreadAngle  = 10f;

        [Header("포탑")]
        [SerializeField] private Transform _turretTransform;
        [SerializeField] private float _turretRotateSpeed = 45f;   // 도/초

        private enum State { Patrol, Detected, Aiming, Firing, Cooldown }
        private State _state = State.Patrol;
        private int _patrolIndex;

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
                    case State.Patrol:
                        DoPatrol();
                        if (dist <= _detectionRange)
                            _state = State.Detected;
                        break;

                    case State.Detected:
                        _agent.isStopped = false;
                        _agent.SetDestination(_target.position);
                        if (dist <= _attackRange)
                        {
                            _agent.isStopped = true;
                            _state = State.Aiming;
                            StartCoroutine(AimAndFire());
                        }
                        break;

                    // Aiming / Firing / Cooldown 은 코루틴이 담당
                }

                yield return null;
            }
        }

        private void DoPatrol()
        {
            if (_patrolPoints == null || _patrolPoints.Length == 0) return;

            _agent.isStopped = false;
            if (!_agent.pathPending && _agent.remainingDistance < 0.5f)
            {
                _patrolIndex = (_patrolIndex + 1) % _patrolPoints.Length;
                _agent.SetDestination(_patrolPoints[_patrolIndex].position);
            }
        }

        private IEnumerator AimAndFire()
        {
            _state = State.Aiming;

            // 1. 포탑을 타겟 방향으로 서서히 회전
            float elapsed = 0f;
            while (elapsed < _aimDuration)
            {
                if (IsDead) yield break;
                RotateTurretToTarget();
                elapsed += Time.deltaTime;
                yield return null;
            }

            // 2. 발사
            _state = State.Firing;
            Fire();

            // 3. 쿨다운
            _state = State.Cooldown;
            yield return new WaitForSeconds(_fireCooldown);

            if (!IsDead)
            {
                _agent.isStopped = false;
                _state = State.Detected;
            }
        }

        private void RotateTurretToTarget()
        {
            if (_turretTransform == null || _target == null) return;

            Vector3 dir = (_target.position - _turretTransform.position).normalized;
            dir.y = 0f;
            Quaternion targetRot = Quaternion.LookRotation(dir);
            _turretTransform.rotation = Quaternion.RotateTowards(
                _turretTransform.rotation,
                targetRot,
                _turretRotateSpeed * Time.deltaTime);
        }

        private void Fire()
        {
            if (_target == null) return;

            Vector3 muzzlePos = _turretTransform != null
                ? _turretTransform.position
                : transform.position + Vector3.up * 1.5f;

            Vector3 rawDir  = (_target.position - muzzlePos).normalized;
            Vector3 fireDir = ApplySpread(rawDir, _accuracy, _maxSpreadAngle);

            if (Physics.Raycast(muzzlePos, fireDir, out RaycastHit hit, _attackRange * 1.5f))
            {
                if (hit.collider.TryGetComponent<TankStatus>(out var tank))
                    tank.TakeDamageServerRpc(_attackDamage);
            }
        }

        protected override void Die()
        {
            StopAllCoroutines();
            base.Die();
        }
    }
}
