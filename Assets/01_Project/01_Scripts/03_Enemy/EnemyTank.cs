using System;
using System.Collections;
using IronSarcophagus.Core;
using IronSarcophagus.Tank;
using UnityEngine;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// 적 전차 AI.
    ///
    /// 상태머신: Patrol → Detected → Aiming → Firing → Cooldown
    ///   Patrol   : _patrolPoints 순찰
    ///   Detected : 플레이어 전차가 _detectionRange 내 진입 → 추격
    ///   Aiming   : _attackRange 내 도착 → 포탑을 천천히 타겟 방향으로 회전 (_aimDuration초)
    ///   Firing   : 명중률 기반 포탄 발사
    ///   Cooldown : _fireCooldown초 대기 → Detected로 복귀
    ///
    /// 부위별 HP (서버 전용, 비동기화):
    ///   Hull / Turret / AmmoRack → Critical: HP 0 → 전차 파괴
    ///   Engine / Track           → HP 0 → 이동 불가 (AI 상태 전환)
    ///
    /// 피격 판정:
    ///   Hull / Turret : ArmorProfile 방향별 장갑 + cos 관통 감쇠
    ///   AmmoRack 직격 + 관통 → 유폭 확률 롤 → 즉사 가능
    ///   Engine / Track : cos angle 배율만 적용
    /// </summary>
    public class EnemyTank : EnemyBase
    {
        [Header("순찰")]
        [SerializeField] private Transform[] _patrolPoints;
        [SerializeField] private float _detectionRange = 60f;

        [Header("전투")]
        [SerializeField] private float _attackRange    = 45f;
        [SerializeField] private float _aimDuration    = 2f;
        [SerializeField] private float _fireCooldown   = 5f;

        [Header("명중률")]
        [Tooltip("0=항상 빗나감, 1=항상 명중")]
        [SerializeField, Range(0f, 1f)] private float _accuracy      = 0.75f;
        [Tooltip("accuracy=0일 때 최대 빗나감 각도(도)")]
        [SerializeField] private float _maxSpreadAngle = 10f;

        [Header("포탑")]
        [SerializeField] private Transform _turretTransform;
        [SerializeField] private float _turretRotateSpeed = 45f;

        [Header("차체 회전")]
        [SerializeField] private float _bodyRotateSpeed    = 30f;
        [SerializeField] private float _bodyAlignThreshold = 20f;

        [Header("투사체")]
        [SerializeField] private ProjectileType _projectileType = ProjectileType.EnemyTankShell;
        [Tooltip("포구 Transform. 미설정 시 포탑 위치 자동 사용")]
        [SerializeField] private Transform      _muzzlePoint;
        [Tooltip("이 전차가 사용하는 탄종 SO.")]
        [SerializeField] private AmmoData       _ammoData;

        [Header("피격 판정")]
        [Tooltip("Hitscan Raycast 대상 레이어 (플레이어 전차 등)")]
        [SerializeField] private LayerMask _hitMask;
        [Tooltip("스플래시 차폐 레이어 (TankGeometry 등)")]
        [SerializeField] private LayerMask _splashOcclusionMask;

        [Header("부위별 HP (서버 전용)")]
        [Tooltip("차체(Hull) 최대 HP. 다른 부위보다 높게 설정 권장.")]
        [SerializeField] private float _maxHullHP = 200f;
        [Tooltip("포탑/엔진/궤도/탄약고의 최대 HP")]
        [SerializeField] private float _maxPartHP = 100f;

        [Header("장갑 (Hull)")]
        [SerializeField] private ArmorProfile _hullArmor   = new ArmorProfile { FrontMm = 120f, SideMm = 60f, RearMm = 40f };

        [Header("장갑 (Turret)")]
        [SerializeField] private ArmorProfile _turretArmor = new ArmorProfile { FrontMm = 100f, SideMm = 60f, RearMm = 40f };

        // ─── 런타임 상태 ─────────────────────────────────────────
        private enum State { Patrol, Detected, Aiming, Firing, Cooldown, Immobilized }
        private State _state = State.Patrol;
        private int   _patrolIndex;

        /// <summary>부위별 HP. 서버 전용 — 클라이언트에 동기화하지 않는다.</summary>
        private EnemyPartHPState _partHP;

        // ─── 초기화 ──────────────────────────────────────────────
        protected override void OnServerSpawn()
        {
            _partHP = EnemyPartHPState.Full(_maxHullHP, _maxPartHP);
            StartCoroutine(AILoop());
        }

#if UNITY_EDITOR
        protected override void Start()
        {
            if (!IsSpawned)
            {
                _partHP = EnemyPartHPState.Full(_maxHullHP, _maxPartHP);
            }
            base.Start();
        }
#endif

        // ─── Gizmos ──────────────────────────────────────────────
        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 1f, 0f, 0.25f);
            Gizmos.DrawWireSphere(transform.position, _detectionRange);

            Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.5f);
            Gizmos.DrawWireSphere(transform.position, _attackRange);

            if (_target != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(transform.position + Vector3.up * 2f, _target.position);
            }
        }

        // ─── AI 루프 ─────────────────────────────────────────────
        private IEnumerator AILoop()
        {
            while (!IsDead)
            {
                if (_target == null) { yield return null; continue; }

                float dist = Vector3.Distance(transform.position, _target.position);
                Debug.DrawLine(transform.position + Vector3.up * 2f, _target.position, Color.cyan);

                switch (_state)
                {
                    case State.Patrol:
                        DoPatrol();
                        if (dist <= _detectionRange)
                            _state = State.Detected;
                        break;

                    case State.Detected:
                        _agent.updateRotation = true;
                        _agent.isStopped = false;
                        _agent.SetDestination(_target.position);
                        if (dist <= _attackRange)
                        {
                            _agent.isStopped = true;
                            _agent.updateRotation = false;
                            _state = State.Aiming;
                            StartCoroutine(AimAndFire());
                        }
                        break;

                    case State.Immobilized:
                        // 이동 불가 — 포탑 조준만 유지
                        RotateTurretToTarget();
                        if (dist <= _attackRange && _state == State.Immobilized)
                        {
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
            _agent.updateRotation = false;

            float elapsed = 0f;
            while (elapsed < _aimDuration)
            {
                if (IsDead) yield break;
                RotateBodyToTarget();
                RotateTurretToTarget();
                elapsed += Time.deltaTime;
                yield return null;
            }

            _state = State.Firing;
            Fire();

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
                bool immobilized = _partHP.Engine <= 0f || _partHP.Track <= 0f;
                _state = immobilized ? State.Immobilized : State.Detected;
                if (!immobilized)
                {
                    _agent.updateRotation = true;
                    _agent.isStopped = false;
                }
            }
        }

        private void RotateBodyToTarget()
        {
            if (_target == null) return;
            Vector3 dir = _target.position - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) return;
            if (Vector3.Angle(transform.forward, dir) <= _bodyAlignThreshold) return;

            transform.rotation = Quaternion.RotateTowards(
                transform.rotation,
                Quaternion.LookRotation(dir),
                _bodyRotateSpeed * Time.deltaTime);
        }

        private void RotateTurretToTarget()
        {
            if (_turretTransform == null || _target == null) return;
            Vector3 dir = (_target.position - _turretTransform.position).normalized;
            dir.y = 0f;
            _turretTransform.rotation = Quaternion.RotateTowards(
                _turretTransform.rotation,
                Quaternion.LookRotation(dir),
                _turretRotateSpeed * Time.deltaTime);
        }

        private void Fire()
        {
            if (_target == null) return;

            Vector3 muzzlePos = _muzzlePoint != null
                ? _muzzlePoint.position
                : _turretTransform != null
                    ? _turretTransform.position
                    : transform.position + Vector3.up * 2f;

            float   speed     = _ammoData != null ? _ammoData.MuzzleVelocity : 150f;
            Vector3 aimTarget = _target.position + Vector3.up;
            if (!TryCalculateLaunchDir(muzzlePos, aimTarget, speed, out Vector3 rawDir))
                rawDir = (aimTarget - muzzlePos).normalized;

            Vector3 fireDir = ApplySpread(rawDir, _accuracy, _maxSpreadAngle);

            // 연출 — 풀에서 투사체 생성
            ProjectilePoolManager.Instance?.Get(_projectileType, muzzlePos, Quaternion.LookRotation(fireDir), fireDir * speed);

            // 판정 — Hitscan
            if (_ammoData == null) return;
            if (!Physics.Raycast(muzzlePos, fireDir, out RaycastHit hit, _attackRange * 2f, _hitMask)) return;

            float tof  = Vector3.Distance(muzzlePos, hit.point) / speed;
            var   info = new DamageInfo
            {
                BaseDamage    = _ammoData.Damage,
                PenetrationMm = _ammoData.PenetrationMm,
                BlastRadius   = _ammoData.BlastRadius,
                AmmoType      = _ammoData.Type,
                HitPoint      = hit.point,
                HitNormal     = hit.normal,
                ProjectileDir = fireDir,
            };
            StartCoroutine(ApplyDamageAfterFlight(info, tof));
        }

        private IEnumerator ApplyDamageAfterFlight(DamageInfo info, float delay)
        {
            yield return new WaitForSeconds(delay);
            SplashDamageUtils.Apply(info, _splashOcclusionMask);
        }

        private static bool TryCalculateLaunchDir(
            Vector3 muzzlePos, Vector3 targetPos, float speed, out Vector3 launchDir)
        {
            Vector3 delta  = targetPos - muzzlePos;
            float   dy     = delta.y;
            Vector3 deltaH = new Vector3(delta.x, 0f, delta.z);
            float   R      = deltaH.magnitude;
            float   g      = -Physics.gravity.y;
            float   v2     = speed * speed;

            float discriminant = v2 * v2 - g * (g * R * R + 2f * dy * v2);
            if (discriminant < 0f) { launchDir = Vector3.zero; return false; }

            float   tanTheta   = (v2 - Mathf.Sqrt(discriminant)) / (g * R);
            float   angle      = Mathf.Atan(tanTheta);
            Vector3 horizontal = deltaH.normalized;
            launchDir = (horizontal * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle)).normalized;
            return true;
        }

        // ─── 피격 판정 ───────────────────────────────────────────

        public override void TakeDamage(DamageInfo info)
        {
            if (IsDead) return;
            if (IsSpawned && !IsServer) return;

            TankPart part = info.HitPart != TankPart.None ? info.HitPart : TankPart.Hull;

            float damage = CalculateDamage(info, part);
            ApplyPartDamage(part, damage);
        }

        /// <summary>
        /// 부위별 최종 데미지를 계산한다.
        ///   Hull / Turret : 방향별 장갑 두께 + cos 관통 감쇠
        ///   기타 부위     : cos angle 배율만 적용
        /// </summary>
        private float CalculateDamage(DamageInfo info, TankPart part)
        {
            if (part == TankPart.Hull || part == TankPart.Turret)
            {
                ArmorProfile armor     = part == TankPart.Hull ? _hullArmor : _turretArmor;
                float        thickness = armor.GetThickness(info.HitNormal, transform.forward);
                bool         penetrated = info.PenetrationMm <= 0f ||
                                          info.EffectivePenetrationMm >= thickness;

                if (!penetrated)
                {
                    Debug.Log($"[EnemyTank] {name}: 도탄 ({part}) " +
                              $"각도={info.HitAngleDeg:F1}° 유효관통={info.EffectivePenetrationMm:F0}mm < {thickness}mm");
                    return info.BaseDamage * GameConst.Enemy.RicochetDamageMult;
                }

                return info.BaseDamage;
            }

            // AmmoRack / Engine / Track : cos angle만
            float cos = info.ProjectileDir.sqrMagnitude > 0f
                ? Mathf.Clamp01(Vector3.Dot(-info.ProjectileDir, info.HitNormal))
                : 1f;
            return info.BaseDamage * cos;
        }

        /// <summary>
        /// 부위 HP를 차감하고 파손 시 효과를 적용한다.
        ///   Critical (Hull / Turret / AmmoRack) : HP 0 → Die()
        ///   Engine / Track                      : HP 0 → 이동 불가
        ///   AmmoRack 관통 시                    : 유폭 확률 롤
        /// </summary>
        private void ApplyPartDamage(TankPart part, float damage)
        {
            float newHP = Mathf.Max(0f, _partHP.Get(part) - damage);
            _partHP.Set(part, newHP);

            // AmmoRack 직격 시 HP가 남아있어도 유폭 확률 체크
            if (part == TankPart.AmmoRack)
            {
                float rackChance = GameConst.Enemy.HeatAmmoRackChance; // 탄약고 직격은 HEAT 확률 적용
                if (UnityEngine.Random.value < rackChance)
                {
                    Debug.Log($"[EnemyTank] {name}: 탄약고 직격 유폭!");
                    _currentHP = 0f;
                    Die();
                    return;
                }
            }

            if (newHP > 0f) return;

            // HP 0 처리
            switch (part)
            {
                case TankPart.Hull:
                case TankPart.Turret:
                case TankPart.AmmoRack:
                    Debug.Log($"[EnemyTank] {name}: {part} 파손 → 전차 파괴");
                    _currentHP = 0f;
                    Die();
                    break;

                case TankPart.Engine:
                case TankPart.Track:
                    Debug.Log($"[EnemyTank] {name}: {part} 파손 → 이동 불가");
                    _agent.isStopped = true;
                    _agent.velocity  = Vector3.zero;
                    if (_state == State.Detected || _state == State.Patrol)
                        _state = State.Immobilized;
                    break;
            }
        }

        protected override void Die()
        {
            StopAllCoroutines();
            base.Die();
        }
    }

    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 적 전차 부위별 HP 구조체. 서버 전용 — 네트워크 직렬화 없음.
    /// </summary>
    [Serializable]
    public struct EnemyPartHPState
    {
        public float Hull;
        public float Turret;
        public float Engine;
        public float Track;
        public float AmmoRack;

        public static EnemyPartHPState Full(float hullHp, float partHp) =>
            new EnemyPartHPState
            {
                Hull     = hullHp,
                Turret   = partHp,
                Engine   = partHp,
                Track    = partHp,
                AmmoRack = partHp,
            };

        public float Get(TankPart part) => part switch
        {
            TankPart.Hull     => Hull,
            TankPart.Turret   => Turret,
            TankPart.Engine   => Engine,
            TankPart.Track    => Track,
            TankPart.AmmoRack => AmmoRack,
            _                 => 0f
        };

        public void Set(TankPart part, float value)
        {
            switch (part)
            {
                case TankPart.Hull:     Hull     = value; break;
                case TankPart.Turret:   Turret   = value; break;
                case TankPart.Engine:   Engine   = value; break;
                case TankPart.Track:    Track    = value; break;
                case TankPart.AmmoRack: AmmoRack = value; break;
            }
        }
    }
}
