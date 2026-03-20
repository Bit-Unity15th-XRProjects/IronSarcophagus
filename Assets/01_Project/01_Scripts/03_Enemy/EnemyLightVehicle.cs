using System.Collections;
using IronSarcophagus.Core;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// 적 경차량 (병력 수송).
    /// 흐름: Approach → Stop → Unload → DriveAway → Despawn
    /// </summary>
    public class EnemyLightVehicle : EnemyBase
    {
        [Header("수송 설정")]
        [SerializeField] private GameObject[] _infantryPrefabs;
        [SerializeField] private float _arrivalDistance  = 50f;
        [SerializeField] private float _unloadInterval   = 1.5f;
        [SerializeField] private float _infantryBackOffset = 3f;
        [SerializeField] private float _infantrySpacing  = 1.5f;

        [Header("이동 속도")]
        [Tooltip("접근 속도 (m/s)")]
        [SerializeField] private float _moveSpeed        = 10f;
        [Tooltip("이탈 속도 (m/s)")]
        [SerializeField] private float _retreatSpeed     = 14f;

        [Header("회전 (최소 회전 반경)")]
        [Tooltip("최대 각속도 (도/초). 낮을수록 회전 반경이 커짐")]
        [SerializeField] private float _turnSpeed        = 60f;
        [Tooltip("급회전 시 최저 속도 비율 (0~1). 0.3이면 풀턴시 30% 속도 유지")]
        [SerializeField] private float _minSpeedRatio    = 0.3f;

        [Header("탐지")]
        [Tooltip("플레이어 탐지 범위 (m). 이 거리 이내로 들어오면 접근 시작")]
        [SerializeField] private float _detectionRange   = 150f;

        [Header("이탈")]
        [Tooltip("퇴각 방향 랜덤 범위 (접근 역방향 기준 ±도)")]
        [SerializeField] private float _retreatAngle     = 60f;
        [Tooltip("디스폰 판정 거리 (m). 목적지까지 이 거리 이내면 디스폰")]
        [SerializeField] private float _despawnDistance  = 500f;
        [Tooltip("디스폰 판정 오차 허용 범위 (m)")]
        [SerializeField] private float _despawnTolerance = 10f;

        private Vector3 _approachDir;
        private Vector3 _retreatDest;
        private bool    _forceAggro;   // 피격/근처 착탄 시 거리 무관 즉시 추적

        // ─── 초기화 ───────────────────────────────────────────────

        protected override void OnServerSpawn()
        {
            _agent.speed        = _moveSpeed;
            _agent.acceleration = _moveSpeed / 0.4f; // 약 0.4초 안에 감속
            _agent.updateRotation = false; // 회전 수동 제어
            _agent.updatePosition = false; // 위치 수동 제어 (차량은 전진 방향으로만 이동)

            if (_target != null)
            {
                Vector3 d = _target.position - transform.position;
                d.y = 0f;
                _approachDir = d.sqrMagnitude > 0f ? d.normalized : transform.forward;
            }
            else
            {
                _approachDir = transform.forward;
            }

            StartCoroutine(AILoop());
        }

        // ─── AI 흐름 ──────────────────────────────────────────────

        private IEnumerator AILoop()
        {
            yield return StartCoroutine(WaitForDetection());
            if (IsDead) yield break;

            yield return StartCoroutine(Approach());
            if (IsDead) yield break;

            yield return StartCoroutine(UnloadInfantry());
            if (IsDead) yield break;

            yield return StartCoroutine(DriveAway());
        }

        // ─── 단계별 구현 ─────────────────────────────────────────

        /// <summary>
        /// 플레이어가 탐지 범위 내에 들어오거나 교전(피격/착탄)이 발생할 때까지 대기.
        /// </summary>
        private IEnumerator WaitForDetection()
        {
            while (!IsDead)
            {
                yield return null;
                if (_target == null) continue;

                if (_forceAggro) break;

                float dist = Vector3.Distance(transform.position, _target.position);
                if (dist <= _detectionRange) break;
            }
        }

        private IEnumerator Approach()
        {
            if (_target == null) yield break;

            _agent.isStopped = false;
            _agent.speed     = _moveSpeed;
            _agent.SetDestination(_target.position);

            Vector3 lastPos        = transform.position;
            float   stagnationTimer = 0f;
            const float StagnationTimeout = 0.3f;

            while (!IsDead)
            {
                yield return null;
                if (_target == null) break;

                float straightDist = Vector3.Distance(transform.position, _target.position);

                // 도착 판정
                if (straightDist <= _arrivalDistance)
                    break;

                // 차량 자체가 움직이고 있으면 타이머 리셋, 멈춰있으면 증가
                if (Vector3.Distance(transform.position, lastPos) > 0.3f)
                {
                    stagnationTimer = 0f;
                    lastPos         = transform.position;
                }
                else
                {
                    stagnationTimer += Time.deltaTime;
                    if (stagnationTimer >= StagnationTimeout)
                        break;
                }

                // 플레이어가 10m 이상 이동했을 때만 경로 재계산
                // (매 프레임 갱신 시 steeringTarget이 튀어 스핀 발생)
                if (!_agent.pathPending &&
                    Vector3.SqrMagnitude(_target.position - _agent.destination) > 100f)
                    _agent.SetDestination(_target.position);

                SteerVehicle(_moveSpeed);
            }

            // 도착 시 퇴각 방향 계산용으로 접근 방향 갱신
            if (_target != null)
            {
                Vector3 d = _target.position - transform.position;
                d.y = 0f;
                if (d.sqrMagnitude > 0f) _approachDir = d.normalized;
            }

            _agent.ResetPath();
            _agent.isStopped = true;

            // Rigidbody가 있으면 물리 속도 즉시 제거
            if (TryGetComponent<Rigidbody>(out var rb))
            {
                rb.linearVelocity  = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            // updatePosition=false이므로 SteerVehicle 호출 중단 = 즉시 정지
            // 안전을 위해 0.4초 대기 (물리 잔여 이동 방지)
            yield return new WaitForSeconds(0.4f);
        }

        private IEnumerator UnloadInfantry()
        {
            _agent.isStopped = true;

            int count = _infantryPrefabs.Length;
            for (int i = 0; i < count; i++)
            {
                if (IsDead) yield break;

                var prefab = _infantryPrefabs[i];
                if (prefab == null)
                {
                    yield return new WaitForSeconds(_unloadInterval);
                    continue;
                }

                // 차량 후방 기준 좌우 배치
                float lateral   = (i - (count - 1) * 0.5f) * _infantrySpacing
                                + Random.Range(-_infantrySpacing * 0.3f, _infantrySpacing * 0.3f);
                float backDepth = _infantryBackOffset
                                + Random.Range(0f, _infantryBackOffset * 0.5f);

                // 차량 후방 스폰 후보 위치 계산
                Vector3 spawnPos = transform.position
                                 - transform.forward * backDepth
                                 + transform.right   * lateral;

                // NavMesh 표면 위치 탐색
                Vector3 navPos = NavMesh.SamplePosition(spawnPos, out NavMeshHit hit, 3f, NavMesh.AllAreas)
                    ? hit.position
                    : spawnPos;

                var go     = Instantiate(prefab, navPos, transform.rotation);
                var netObj = go.GetComponent<NetworkObject>();
                if (netObj != null && IsServer && IsSpawned)
                    netObj.Spawn();

                // WaveManager와 동일하게 agent.Warp로 NavMesh 표면에 정확히 배치
                // (baseOffset은 프리팹 설정값을 유지, Warp가 그 오프셋을 반영해 배치)
                if (go.TryGetComponent<NavMeshAgent>(out var spawnedAgent))
                    spawnedAgent.Warp(navPos);

                if (go.TryGetComponent<EnemyBase>(out var enemy))
                    enemy.SetTarget(_target);

                yield return new WaitForSeconds(_unloadInterval);
            }
        }

        private IEnumerator DriveAway()
        {
            // 접근 역방향에서 ±_retreatAngle 범위 내 랜덤 방향
            float   angle      = Random.Range(-_retreatAngle, _retreatAngle);
            Vector3 retreatDir = Quaternion.Euler(0f, angle, 0f) * (-_approachDir);
            retreatDir.y = 0f;
            retreatDir   = retreatDir.normalized;

            // 목적지: retreatDir 방향으로 _despawnDistance 거리 지점
            Vector3 rawDest = transform.position + retreatDir * _despawnDistance;
            if (NavMesh.SamplePosition(rawDest, out NavMeshHit hit, 20f, NavMesh.AllAreas))
                _retreatDest = hit.position;
            else
                _retreatDest = rawDest; // NavMesh 밖이어도 에이전트가 최근접 지점까지 이동

            _agent.isStopped = false;
            _agent.speed     = _retreatSpeed;
            _agent.SetDestination(_retreatDest);

            while (!IsDead)
            {
                yield return null;

                SteerVehicle(_retreatSpeed);

                // 목적지까지 남은 거리가 허용 오차 이내면 디스폰
                if (Vector3.Distance(transform.position, _retreatDest) <= _despawnTolerance)
                {
                    Despawn();
                    yield break;
                }
            }
        }

        // ─── 조향 ─────────────────────────────────────────────────

        /// <summary>
        /// 최소 회전 반경 방식 차량 조향.
        /// NavMesh 경로의 다음 웨이포인트(steeringTarget)를 향해 회전하면서
        /// 전진 방향으로만 이동한다. 급회전 시 속도를 줄여 호를 그리게 한다.
        /// </summary>
        private void SteerVehicle(float maxSpeed)
        {
            // NavMesh 경로상 다음 조향 목표
            Vector3 dir = _agent.steeringTarget - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return;
            dir = dir.normalized;

            // 현재 전방과 목표 방향의 각도 차이
            float angleDiff = Vector3.Angle(transform.forward, dir);

            // 각도 차이가 클수록 속도 감소 (최저 _minSpeedRatio 보장)
            float speedFactor = Mathf.Lerp(1f, _minSpeedRatio, Mathf.Clamp01(angleDiff / 90f));
            float speed       = maxSpeed * speedFactor;

            // 목표 방향으로 회전
            Quaternion targetRot = Quaternion.LookRotation(dir);
            transform.rotation   = Quaternion.RotateTowards(
                transform.rotation, targetRot, _turnSpeed * Time.deltaTime);

            // 현재 전방 방향으로 전진 (차량은 옆으로 미끄러지지 않음)
            transform.position += transform.forward * speed * Time.deltaTime;

            // NavMeshAgent 내부 위치를 실제 위치에 동기화
            _agent.nextPosition = transform.position;
        }

        // ─── 탐지 / 교전 반응 ─────────────────────────────────────

        /// <summary>근처 착탄 시 외부에서 호출. 거리 무관 즉시 추적 시작.</summary>
        public void ReceiveNearbyImpact()
        {
            if (!IsDead) _forceAggro = true;
        }

        public override void TakeDamage(DamageInfo info)
        {
            _forceAggro = true;   // 직접 피격 → 즉시 추적
            base.TakeDamage(info);
        }

        // ─── 유틸 ─────────────────────────────────────────────────

        private void Despawn()
        {
            if (IsSpawned) NetworkObject.Despawn();
            else           Destroy(gameObject);
        }

        protected override void Die()
        {
            StopAllCoroutines();
            base.Die();
        }
    }
}
