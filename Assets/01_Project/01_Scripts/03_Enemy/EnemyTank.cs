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

        [Header("차체 회전")]
        [Tooltip("\ucc28\uccb4 \ud68c\uc804 \uc18d\ub3c4 (\ub3c4/\ucd08)")]
        [SerializeField] private float _bodyRotateSpeed    = 30f;
        [Tooltip("\uc774 \uac01\ub3c4 \uc774\ub0b4\uba74 \uc774\ubbf8 \uc815\uba74 \ud601\ub2e8 \u2192 \uc2a4\ud0b5 (\ub3c4)")]
        [SerializeField] private float _bodyAlignThreshold = 20f;

        [Header("투사체")]
        [Tooltip("EnemyProjectile 컴포넌트가 붙은 프리팹")]
        [SerializeField] private GameObject _projectilePrefab;
        [Tooltip("포구 Transform. 미설정 시 포탑 위치 자동 사용")]
        [SerializeField] private Transform  _muzzlePoint;

        private enum State { Patrol, Detected, Aiming, Firing, Cooldown }
        private State _state = State.Patrol;
        private int _patrolIndex;

        protected override void OnServerSpawn()
        {
            StartCoroutine(AILoop());
        }

        private void OnDrawGizmos()
        {
            // 탐지 범위 (노랑)
            Gizmos.color = new Color(1f, 1f, 0f, 0.25f);
            Gizmos.DrawWireSphere(transform.position, _detectionRange);

            // 공격 범위 (빨강)
            Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.5f);
            Gizmos.DrawWireSphere(transform.position, _attackRange);

            // 타겟 방향선 (하늘색)
            if (_target != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(transform.position + Vector3.up * 2f, _target.position);
            }
        }

        private IEnumerator AILoop()
        {
            while (!IsDead)
            {
                if (_target == null) { yield return null; continue; }

                float dist = Vector3.Distance(transform.position, _target.position);

                // 씬뷰 런타임 시각화
                Debug.DrawLine(transform.position + Vector3.up * 2f, _target.position, Color.cyan);

                switch (_state)
                {
                    case State.Patrol:
                        DoPatrol();
                        if (dist <= _detectionRange)
                            _state = State.Detected;
                        break;

                    case State.Detected:
                        _agent.updateRotation = true;   // 이동 중 NavMesh 자동 회전
                        _agent.isStopped = false;
                        _agent.SetDestination(_target.position);
                        if (dist <= _attackRange)
                        {
                            _agent.isStopped = true;
                            _agent.updateRotation = false;  // 정지 후 수동 회전으로 전환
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
            _agent.updateRotation = false;  // 수동 회전 전권 확보

            // 1. 조준 단계: 차체 정렬 + 포탑 회전
            float elapsed = 0f;
            while (elapsed < _aimDuration)
            {
                if (IsDead) yield break;
                RotateBodyToTarget();
                RotateTurretToTarget();
                elapsed += Time.deltaTime;
                yield return null;
            }

            // 2. 발사
            _state = State.Firing;
            Fire();

            // 3. 쿨다운: 차체 + 포탑 방향 유지
            _state = State.Cooldown;
            float cooldown = 0f;
            while (cooldown < _fireCooldown)
            {
                if (IsDead) yield break;
                RotateBodyToTarget();
                RotateTurretToTarget();
                cooldown += Time.deltaTime;
                yield return null;
            }

            if (!IsDead)
            {
                _agent.updateRotation = true;
                _agent.isStopped = false;
                _state = State.Detected;
            }
        }

        private void RotateBodyToTarget()
        {
            if (_target == null) return;

            Vector3 dir = _target.position - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) return;

            // 이미 충분히 정면을 바라보면 회전 생략
            if (Vector3.Angle(transform.forward, dir) <= _bodyAlignThreshold) return;

            Quaternion targetRot = Quaternion.LookRotation(dir);
            transform.rotation = Quaternion.RotateTowards(
                transform.rotation,
                targetRot,
                _bodyRotateSpeed * Time.deltaTime);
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
            if (_target == null || _projectilePrefab == null)
            {
                if (_projectilePrefab == null)
                    Debug.LogWarning($"[EnemyTank] {name}: _projectilePrefab이 설정되지 않았습니다.");
                return;
            }

            Vector3 muzzlePos = _muzzlePoint != null
                ? _muzzlePoint.position
                : _turretTransform != null
                    ? _turretTransform.position
                    : transform.position + Vector3.up * 2f;

            // 중력 보정 발사 각도 역산 — 실패 시 직선 조준으로 폴백
            Vector3 aimTarget = _target.position + Vector3.up;  // 전차 중심부
            Vector3 rawDir;
            if (!EnemyProjectile.TryCalculateLaunchDir(muzzlePos, aimTarget, 150f, out rawDir))
                rawDir = (aimTarget - muzzlePos).normalized;    // 사정 거리 이초 시 직선 조준

            Vector3 fireDir = ApplySpread(rawDir, _accuracy, _maxSpreadAngle);

            var go = Instantiate(_projectilePrefab, muzzlePos, Quaternion.LookRotation(fireDir));
            if (go.TryGetComponent<EnemyProjectile>(out var proj))
                proj.Init(_attackDamage);
        }

        protected override void Die()
        {
            StopAllCoroutines();
            base.Die();
        }
    }
}
