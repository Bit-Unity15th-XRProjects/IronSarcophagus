using System;
using System.Collections;
using IronSarcophagus.Core;
using IronSarcophagus.Tank;
using UnityEngine;
using UnityEngine.AI;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// 적 전차 AI.
    ///
    /// 상태머신: Idle → Alert → Combat ↔ Repositioning
    ///                              ↓ (시야 상실)
    ///                           Tracking → Idle (경계 소멸)
    ///   Immobilized : Engine/Track 파괴 시 이동 불가, 포탑 사격만 유지
    ///
    /// 경계 수치 (0~100):
    ///   - 시야각(전방 _fovHalfAngle*2°) 내 + 노출도 높음   → 빠른 증가
    ///   - 시야각 내 + 일부 차폐 (20~80% 노출)             → 보통 증가
    ///   - 시야각 외 + 근접 범위(_detectionRange*40%) 이내  → 느린 증가
    ///   - 80% 이상 차폐 or 모든 범위 이탈                  → 증가 없음
    ///
    /// 어그로:
    ///   직접 피격(TakeDamage) → 경계 즉시 최대 + Combat
    ///   근처 착탄(ReceiveNearbyImpact) → 경계 급상승
    ///
    /// 차폐 판정: 총구 → 플레이어 5개 포인트 Linecast, 노출 비율로 계산
    /// 재배치: 12방향 후보 중 NavMesh + 시야 확보 가능한 위치 탐색
    /// LKP: 시야 상실 시 마지막 목격 위치로 추적 (30초 경계 유지)
    ///
    /// 부위별 HP (서버 전용):
    ///   Hull / Turret / AmmoRack → Critical: HP 0 → 전차 파괴
    ///   Engine / Track           → HP 0 → Immobilized
    /// </summary>
    public class EnemyTank : EnemyBase
    {
        // ─── Inspector ───────────────────────────────────────────

        [Header("경계 시스템")]
        [Tooltip("시야 탐지 최대 범위 (m)")]
        [SerializeField] private float     _detectionRange     = 60f;
        [Tooltip("전방 시야각 절반 (도). 120° 시야 → 60 입력")]
        [SerializeField] private float     _fovHalfAngle       = 60f;
        [Tooltip("FOV 외 근접 감지 범위 비율. detectionRange * 이 값")]
        [SerializeField] private float     _nearPerceptionMult = 0.4f;
        [Tooltip("노출도 높을 때 경계 증가 속도 (초당)")]
        [SerializeField] private float     _awarenessFastRate  = 30f;
        [Tooltip("일부 차폐 시 경계 증가 속도 (초당)")]
        [SerializeField] private float     _awarenessNormRate  = 15f;
        [Tooltip("FOV 외 근접 감지 경계 증가 속도 (초당)")]
        [SerializeField] private float     _awarenessSlowRate  =  5f;
        [Tooltip("시야 이탈 후 경계 감소 속도 (초당)")]
        [SerializeField] private float     _awarenessDecayRate = 10f;
        [Tooltip("경계 최대 후 시야 상실 시 유지 시간 (초)")]
        [SerializeField] private float     _combatRetainTime   = 30f;
        [Tooltip("시야 차폐 판정 레이어 (지형, 건물 등 환경 오브젝트)")]
        [SerializeField] private LayerMask _coverMask;

        [Header("전투")]
        [SerializeField] private float _attackRange  = 45f;
        [SerializeField] private float _aimDuration  = 2f;
        [SerializeField] private float _fireCooldown = 5f;

        [Header("이동")]
        [SerializeField] private float _moveSpeed      = 8f;
        [SerializeField] private float _alertMoveSpeed = 3f;

        [Header("명중률")]
        [Tooltip("0=항상 빗나감, 1=항상 명중")]
        [SerializeField, Range(0f, 1f)] private float _accuracy       = 0.75f;
        [Tooltip("accuracy=0일 때 최대 빗나감 각도 (도)")]
        [SerializeField] private float _maxSpreadAngle = 10f;

        [Header("포탑")]
        [SerializeField] private Transform _turretTransform;
        [SerializeField] private float     _turretRotateSpeed = 45f;

        [Header("차체 회전")]
        [SerializeField] private float _bodyRotateSpeed    = 30f;
        [SerializeField] private float _bodyAlignThreshold = 20f;

        [Header("재배치")]
        [Tooltip("사격 가능 위치 탐색 반경 (m)")]
        [SerializeField] private float _repositionRadius = 20f;

        [Header("투사체")]
        [SerializeField] private ProjectileType _projectileType = ProjectileType.EnemyTankShell;
        [Tooltip("포구 Transform. 미설정 시 포탑 위치 자동 사용")]
        [SerializeField] private Transform      _muzzlePoint;
        [Tooltip("이 전차가 사용하는 탄종 SO")]
        [SerializeField] private AmmoData       _ammoData;

        [Header("피격 판정")]
        [Tooltip("Hitscan Raycast 대상 레이어 (플레이어 전차 등)")]
        [SerializeField] private LayerMask _hitMask;
        [Tooltip("스플래시 차폐 레이어 (TankGeometry 등)")]
        [SerializeField] private LayerMask _splashOcclusionMask;

        [Header("부위별 HP (서버 전용)")]
        [SerializeField] private float _maxHullHP = 200f;
        [SerializeField] private float _maxPartHP = 100f;

        [Header("장갑 (Hull)")]
        [SerializeField] private ArmorProfile _hullArmor   = new ArmorProfile { FrontMm = 120f, SideMm = 60f, RearMm = 40f };

        [Header("장갑 (Turret)")]
        [SerializeField] private ArmorProfile _turretArmor = new ArmorProfile { FrontMm = 100f, SideMm = 60f, RearMm = 40f };

        // ─── 상수 ────────────────────────────────────────────────

        private const float AwarenessMax              = 100f;
        private const int   ExposureCheckPointCount   = 5;
        private const float ExposureOccludeThreshold  = 0.2f; // 20% 미만 노출 → 차단 간주

        // ─── 상태 ────────────────────────────────────────────────

        private enum State { Idle, Alert, Combat, Repositioning, Tracking, Immobilized }
        private State _state = State.Idle;

        // ─── 경계 수치 ────────────────────────────────────────────

        private float   _awareness         = 0f;
        private float   _combatRetainTimer = 0f;
        private Vector3 _lastKnownPos;

        // ─── 전투 플래그 ──────────────────────────────────────────

        private bool _isFiring           = false;
        private bool _repositionDestSet  = false;

        // ─── 부위별 HP ────────────────────────────────────────────

        private EnemyPartHPState _partHP;

        // ─── 초기화 ──────────────────────────────────────────────

        protected override void OnServerSpawn()
        {
            _partHP          = EnemyPartHPState.Full(_maxHullHP, _maxPartHP);
            _agent.speed     = _moveSpeed;
            _agent.isStopped = true;
            StartCoroutine(AILoop());
        }

#if UNITY_EDITOR
        protected override void Start()
        {
            if (!IsSpawned)
            {
                _partHP      = EnemyPartHPState.Full(_maxHullHP, _maxPartHP);
                _agent.speed = _moveSpeed;
            }
            base.Start();
        }
#endif

        // ─── Gizmos ──────────────────────────────────────────────

        private void OnDrawGizmos()
        {
            // 탐지 범위 (노란)
            Gizmos.color = new Color(1f, 1f, 0f, 0.2f);
            Gizmos.DrawWireSphere(transform.position, _detectionRange);

            // 근접 감지 범위 (파란)
            Gizmos.color = new Color(0f, 0.5f, 1f, 0.2f);
            Gizmos.DrawWireSphere(transform.position, _detectionRange * _nearPerceptionMult);

            // 공격 범위 (빨간)
            Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.4f);
            Gizmos.DrawWireSphere(transform.position, _attackRange);

            if (_target != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(transform.position + Vector3.up * 2f, _target.position);
            }

#if UNITY_EDITOR
            if (Application.isPlaying)
            {
                // 경계 수치 시각화 — 초록(0) → 빨강(최대)
                float t = _awareness / AwarenessMax;
                Gizmos.color = Color.Lerp(Color.green, Color.red, t);
                Gizmos.DrawWireSphere(transform.position + Vector3.up * 3.5f, 0.4f + t * 0.8f);
            }
#endif
        }

        // ─── AI 루프 ─────────────────────────────────────────────

        private IEnumerator AILoop()
        {
            while (!IsDead)
            {
                if (_target == null) { yield return null; continue; }

                UpdateAwareness();
                UpdateStateFromAwareness();

#if UNITY_EDITOR
                Debug.DrawLine(transform.position + Vector3.up * 2f, _target.position, Color.cyan);
#endif

                switch (_state)
                {
                    // ── Idle ──────────────────────────────────────
                    case State.Idle:
                        _agent.isStopped = true;
                        break;

                    // ── Alert ─────────────────────────────────────
                    case State.Alert:
                        _agent.speed          = _alertMoveSpeed;
                        _agent.isStopped      = false;
                        _agent.updateRotation = true;
                        _agent.SetDestination(_target.position);
                        RotateTurretToTarget();
                        break;

                    // ── Combat ────────────────────────────────────
                    case State.Combat:
                        _combatRetainTimer    = _combatRetainTime; // 시야 확보 중 타이머 리셋
                        _lastKnownPos         = _target.position;
                        _agent.speed          = _moveSpeed;
                        _agent.isStopped      = true;
                        _agent.updateRotation = false;
                        RotateBodyToTarget();
                        RotateTurretToTarget();

                        if (!_isFiring)
                        {
                            if (CanShootTarget())
                                StartCoroutine(AimAndFire());
                            else
                            {
                                _repositionDestSet = false;
                                _state = State.Repositioning;
                            }
                        }
                        break;

                    // ── Repositioning ─────────────────────────────
                    case State.Repositioning:
                        RotateTurretToTarget();

                        if (!_repositionDestSet)
                        {
                            if (TryFindRepositionPoint(out Vector3 repoPos))
                            {
                                _agent.speed          = _moveSpeed;
                                _agent.isStopped      = false;
                                _agent.updateRotation = true;
                                _agent.SetDestination(repoPos);
                                _repositionDestSet = true;
                            }
                            else
                            {
                                _state = State.Combat; // 위치 못 찾으면 그냥 교전 유지
                            }
                        }
                        else if (!_agent.pathPending && _agent.remainingDistance < 1f)
                        {
                            _repositionDestSet = false;
                            _state = CanShootTarget() ? State.Combat : State.Idle;
                        }
                        break;

                    // ── Tracking ──────────────────────────────────
                    case State.Tracking:
                        _combatRetainTimer -= Time.deltaTime;
                        if (_combatRetainTimer < 0f) _combatRetainTimer = 0f;

                        _agent.speed          = _moveSpeed;
                        _agent.isStopped      = false;
                        _agent.updateRotation = true;
                        _agent.SetDestination(_lastKnownPos);
                        RotateTurretToTarget();
                        break;

                    // ── Immobilized ───────────────────────────────
                    case State.Immobilized:
                        RotateTurretToTarget();
                        if (!_isFiring && CanShootTarget() &&
                            Vector3.Distance(transform.position, _target.position) <= _attackRange)
                            StartCoroutine(AimAndFire());
                        break;
                }

                yield return null;
            }
        }

        // ─── 경계 수치 ────────────────────────────────────────────

        private void UpdateAwareness()
        {
            if (_target == null) return;

            float dist      = Vector3.Distance(transform.position, _target.position);
            bool  inFov     = dist <= _detectionRange && IsInFOV();
            float exposure  = inFov ? CalculateExposure() : 0f;
            bool  nearPerc  = !inFov && dist <= _detectionRange * _nearPerceptionMult;

            float rate = 0f;
            if (inFov)
            {
                if      (exposure >= 0.8f) rate = _awarenessFastRate;
                else if (exposure >= ExposureOccludeThreshold) rate = _awarenessNormRate;
                // 20% 미만 노출 → rate = 0 (차폐 상태)
            }
            else if (nearPerc)
            {
                rate = _awarenessSlowRate;
            }

            if (rate > 0f)
            {
                _awareness    = Mathf.Min(_awareness + rate * Time.deltaTime, AwarenessMax);
                _lastKnownPos = _target.position;
            }
            else if (_combatRetainTimer <= 0f)
            {
                // 타이머 없음 + 시야 이탈 → 감소
                _awareness = Mathf.Max(0f, _awareness - _awarenessDecayRate * Time.deltaTime);
            }
        }

        private void UpdateStateFromAwareness()
        {
            if (_state == State.Immobilized || _state == State.Repositioning) return;

            switch (_state)
            {
                case State.Idle:
                    if (_awareness > 0f) _state = State.Alert;
                    break;

                case State.Alert:
                    if      (_awareness >= AwarenessMax) _state = State.Combat;
                    else if (_awareness <= 0f)           _state = State.Idle;
                    break;

                case State.Combat:
                    // 시야 상실 → Tracking
                    if (!IsPlayerVisible())
                    {
                        _state = State.Tracking;
                        // retain timer는 Combat에서 매 프레임 리셋했으므로 최대값 유지됨
                    }
                    break;

                case State.Tracking:
                    if (IsPlayerVisible())   _state = State.Combat;  // 재발견 → 즉시 전투
                    else if (_awareness <= 0f) _state = State.Idle;  // 경계 소멸 → 대기
                    break;
            }
        }

        // ─── 어그로 (공개 메서드) ─────────────────────────────────

        /// <summary>직접 피격 시 호출. 경계를 즉시 최대로 올리고 Combat으로 전환한다.</summary>
        public void ReceiveAggro()
        {
            _awareness         = AwarenessMax;
            _combatRetainTimer = _combatRetainTime;
            if (_target != null) _lastKnownPos = _target.position;

            if (_state != State.Immobilized)
            {
                _repositionDestSet = false;
                _state = State.Combat;
            }
        }

        /// <summary>근처 착탄 시 호출. 경계를 급상승시킨다.</summary>
        public void ReceiveNearbyImpact()
        {
            _awareness = Mathf.Min(_awareness + GameConst.Enemy.NearImpactAwarenessBoost, AwarenessMax);
            if (_state == State.Idle) _state = State.Alert;
            if (_awareness >= AwarenessMax && _state != State.Immobilized)
                _state = State.Combat;
        }

        // ─── 시야 판정 ───────────────────────────────────────────

        private bool IsInFOV()
        {
            if (_target == null) return false;
            Vector3 dir = (_target.position - transform.position);
            dir.y = 0f;
            return Vector3.Angle(transform.forward, dir) <= _fovHalfAngle;
        }

        private bool IsPlayerVisible()
        {
            if (_target == null) return false;
            float dist     = Vector3.Distance(transform.position, _target.position);
            bool  inFov    = dist <= _detectionRange && IsInFOV();
            float exposure = inFov ? CalculateExposure() : 0f;
            bool  nearPerc = !inFov && dist <= _detectionRange * _nearPerceptionMult;
            return (inFov && exposure > ExposureOccludeThreshold) || nearPerc;
        }

        /// <summary>
        /// 총구 → 플레이어 5개 포인트 Linecast로 노출 비율을 계산한다.
        /// 반환값: 0 = 완전 차폐, 1 = 완전 노출
        /// </summary>
        private float CalculateExposure()
        {
            if (_target == null) return 0f;

            Vector3 origin = GetMuzzlePos();
            var     col    = _target.GetComponent<Collider>();

            Vector3[] points;
            if (col != null)
            {
                Vector3 c = col.bounds.center;
                Vector3 e = col.bounds.extents * 0.8f;
                points = new[]
                {
                    c,
                    c + Vector3.up    * e.y,
                    c - Vector3.up    * e.y,
                    c + Vector3.right * e.x,
                    c - Vector3.right * e.x,
                };
            }
            else
            {
                Vector3 p = _target.position;
                points = new[] { p + Vector3.up, p + Vector3.up * 2f, p, p + Vector3.right, p - Vector3.right };
            }

            int visible = 0;
            foreach (var point in points)
            {
                Vector3 dir  = point - origin;
                float   dist = dir.magnitude;
                if (!Physics.Raycast(origin, dir / dist, dist, _coverMask))
                    visible++;
            }

            return visible / (float)ExposureCheckPointCount;
        }

        // ─── 사격 가능 판정 ──────────────────────────────────────

        private bool CanShootTarget()
        {
            if (_target == null) return false;
            Vector3 origin   = GetMuzzlePos();
            Vector3 toTarget = _target.position + Vector3.up - origin;
            return !Physics.Raycast(origin, toTarget.normalized, toTarget.magnitude, _coverMask);
        }

        // ─── 재배치 ──────────────────────────────────────────────

        private bool TryFindRepositionPoint(out Vector3 result)
        {
            const int attempts = 12;
            for (int i = 0; i < attempts; i++)
            {
                float   angle     = (i / (float)attempts) * 360f;
                Vector3 candidate = transform.position +
                    Quaternion.Euler(0f, angle, 0f) * Vector3.forward * _repositionRadius;

                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 3f, NavMesh.AllAreas))
                    continue;

                Vector3 checkOrigin = hit.position + Vector3.up * 2f;
                Vector3 toTarget    = _target.position + Vector3.up - checkOrigin;
                if (!Physics.Raycast(checkOrigin, toTarget.normalized, toTarget.magnitude, _coverMask))
                {
                    result = hit.position;
                    return true;
                }
            }

            result = Vector3.zero;
            return false;
        }

        // ─── 전투 로직 ───────────────────────────────────────────

        private IEnumerator AimAndFire()
        {
            _isFiring             = true;
            _agent.updateRotation = false;

            float elapsed = 0f;
            while (elapsed < _aimDuration)
            {
                if (IsDead || (_state != State.Combat && _state != State.Immobilized))
                {
                    _isFiring = false;
                    yield break;
                }
                RotateBodyToTarget();
                RotateTurretToTarget();
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (!IsDead && (_state == State.Combat || _state == State.Immobilized))
                Fire();

            float cooldown = 0f;
            while (cooldown < _fireCooldown)
            {
                if (IsDead) { _isFiring = false; yield break; }
                RotateBodyToTarget();
                RotateTurretToTarget();
                cooldown += Time.deltaTime;
                yield return null;
            }

            _isFiring = false;
        }

        private void RotateBodyToTarget()
        {
            if (_target == null) return;
            Vector3 dir = _target.position - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) return;
            if (Vector3.Angle(transform.forward, dir) <= _bodyAlignThreshold) return;
            transform.rotation = Quaternion.RotateTowards(
                transform.rotation, Quaternion.LookRotation(dir), _bodyRotateSpeed * Time.deltaTime);
        }

        private void RotateTurretToTarget()
        {
            if (_turretTransform == null || _target == null) return;
            Vector3 dir = (_target.position - _turretTransform.position).normalized;
            dir.y = 0f;
            _turretTransform.rotation = Quaternion.RotateTowards(
                _turretTransform.rotation, Quaternion.LookRotation(dir), _turretRotateSpeed * Time.deltaTime);
        }

        private Vector3 GetMuzzlePos() =>
            _muzzlePoint      != null ? _muzzlePoint.position :
            _turretTransform  != null ? _turretTransform.position :
            transform.position + Vector3.up * 2f;

        private void Fire()
        {
            if (_target == null) return;

            Vector3 muzzlePos = GetMuzzlePos();
            float   speed     = _ammoData != null ? _ammoData.MuzzleVelocity : 150f;
            Vector3 aimTarget = _target.position + Vector3.up;

            if (!TryCalculateLaunchDir(muzzlePos, aimTarget, speed, out Vector3 rawDir))
                rawDir = (aimTarget - muzzlePos).normalized;

            Vector3 fireDir = ApplySpread(rawDir, _accuracy, _maxSpreadAngle);

            ProjectilePoolManager.Instance?.Get(
                _projectileType, muzzlePos, Quaternion.LookRotation(fireDir), fireDir * speed);

            NotifyFired(muzzlePos);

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
            NotifyImpact(info);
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

            TankPart part   = info.HitPart != TankPart.None ? info.HitPart : TankPart.Hull;
            float    damage = CalculateDamage(info, part);
            ApplyPartDamage(part, damage);

            ReceiveAggro(); // 피격 시 즉시 경계 최대 + Combat
        }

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

            float cos = info.ProjectileDir.sqrMagnitude > 0f
                ? Mathf.Clamp01(Vector3.Dot(-info.ProjectileDir, info.HitNormal))
                : 1f;
            return info.BaseDamage * cos;
        }

        private void ApplyPartDamage(TankPart part, float damage)
        {
            float newHP = Mathf.Max(0f, _partHP.Get(part) - damage);
            _partHP.Set(part, newHP);

            if (part == TankPart.AmmoRack)
            {
                float rackChance = GameConst.Enemy.HeatAmmoRackChance;
                if (UnityEngine.Random.value < rackChance)
                {
                    Debug.Log($"[EnemyTank] {name}: 탄약고 직격 유폭!");
                    _currentHP = 0f;
                    Die();
                    return;
                }
            }

            if (newHP > 0f) return;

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
