using System;
using IronSarcophagus.Core;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// 모든 적 유닛의 공통 기반 클래스.
    /// HP 관리, 사망 처리, NavMeshAgent 참조를 제공한다.
    /// AI 로직은 서버에서만 동작한다.
    ///
    /// 의존 관계:
    ///   - WaveManager → SetTarget(), OnDied 구독
    ///   - TankStatus  → TakeDamageServerRpc() (서브클래스에서 호출)
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public abstract class EnemyBase : NetworkBehaviour, IDamageable
    {
        [Header("HP")]
        [SerializeField] protected float _maxHP = 100f;

        protected float _currentHP;
        protected NavMeshAgent _agent;
        protected Transform _target;    // 플레이어 전차 Transform

        /// <summary>사망 시 발생. WaveManager가 구독하여 적 수를 추적한다.</summary>
        public event Action OnDied;

        /// <summary>발사 시 발생. 매개변수: 포구 위치. EnemyVFXHandler가 Muzzle VFX에 구독.</summary>
        public event Action<Vector3> OnFired;

        /// <summary>착탄 확정 시 발생. EnemyVFXHandler가 착탄 VFX에 구독.</summary>
        public event Action<DamageInfo> OnImpact;

        public bool IsDead => _currentHP <= 0f;

        protected virtual void Awake()
        {
            _agent     = GetComponent<NavMeshAgent>();
            _currentHP = _maxHP;

            // 적끼리 NavMesh 회피 비활성 — 서로 밀어내는 현상 방지
            _agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;

            // 적끼리 물리 충돌 비활성 — 같은 레이어 오브젝트 간 콜라이더 충돌 무시
            Physics.IgnoreLayerCollision(gameObject.layer, gameObject.layer, true);
        }

        public override void OnNetworkSpawn()
        {
            // 클라이언트는 AI 비활성 — 서버만 NavMesh 이동 제어
            if (!IsServer)
            {
                _agent.enabled = false;
                return;
            }
            OnServerSpawn();
        }

        /// <summary>서버 스폰 시 호출. 서브클래스에서 AI 루프를 시작한다.</summary>
        protected virtual void OnServerSpawn() { }

#if UNITY_EDITOR
        /// <summary>
        /// 에디터 단독 테스트용 — NGO 없이도 AI가 동작하도록 Start()에서 우회 시작.
        /// NetworkObject가 Spawn되지 않은 상태(Host 미시작)일 때만 동작.
        /// </summary>
        protected virtual void Start()
        {
            if (!IsSpawned)
            {
                _currentHP = _maxHP;
                _agent     = GetComponent<NavMeshAgent>();
                OnServerSpawn();
            }
        }
#endif

        /// <summary>WaveManager가 스폰 후 타겟을 주입한다.</summary>
        public void SetTarget(Transform target)
        {
            _target = target;
        }

        /// <summary>
        /// 피해를 적용한다. 서버에서만 호출.
        /// 기본 구현은 BaseDamage를 그대로 사용한다 (각도 무시).
        /// EnemyTank 등 서브클래스에서 오버라이드하여 각도·관통 판정을 추가한다.
        /// </summary>
        public virtual void TakeDamage(DamageInfo info)
        {
            if (IsDead) return;
            // NGO 실행 중일 때만 서버 권한 체크. 에디터 단독 테스트(IsSpawned=false)는 통과.
            if (IsSpawned && !IsServer) return;
            _currentHP = Mathf.Max(0f, _currentHP - info.BaseDamage);
#if UNITY_EDITOR
            Debug.Log($"[EnemyBase] {name} 피격 — 데미지 {info.BaseDamage} / HP {_currentHP:F0}/{_maxHP:F0}");
#endif
            if (_currentHP <= 0f)
                Die();
        }

        protected virtual void Die()
        {
            if (_agent != null) _agent.isStopped = true;
            OnDied?.Invoke();
            // NetworkObject 제거는 WaveManager 또는 외부에서 담당
        }

        // ─── 이벤트 발행 헬퍼 ────────────────────────────────────

        /// <summary>서브클래스에서 발사 시 호출. EnemyVFXHandler에 Muzzle VFX를 알린다.</summary>
        protected void NotifyFired(Vector3 muzzlePos) => OnFired?.Invoke(muzzlePos);

        /// <summary>서브클래스에서 착탄 확정 시 호출. EnemyVFXHandler에 착탄 VFX를 알린다.</summary>
        protected void NotifyImpact(DamageInfo info) => OnImpact?.Invoke(info);

        // ─── 공통 유틸리티 ───────────────────────────────────────

        /// <summary>
        /// 명중률에 따라 발사 방향에 랜덤 퍼짐을 적용한다.
        /// accuracy=1.0 → 퍼짐 없음 (정확), accuracy=0.0 → maxSpreadAngle 최대 퍼짐
        /// </summary>
        /// <param name="direction">원본 발사 방향 (normalized)</param>
        /// <param name="accuracy">명중률 0~1</param>
        /// <param name="maxSpreadAngle">accuracy=0일 때 최대 퍼짐 각도 (도)</param>
        protected static Vector3 ApplySpread(Vector3 direction, float accuracy, float maxSpreadAngle)
        {
            float spreadAngle = maxSpreadAngle * (1f - Mathf.Clamp01(accuracy));
            if (spreadAngle <= 0f) return direction;

            Quaternion yaw   = Quaternion.AngleAxis(UnityEngine.Random.Range(-spreadAngle, spreadAngle), Vector3.up);
            Quaternion pitch = Quaternion.AngleAxis(UnityEngine.Random.Range(-spreadAngle, spreadAngle), Vector3.right);
            return (yaw * pitch * direction).normalized;
        }
    }
}
