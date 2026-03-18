using System.Collections;
using IronSarcophagus.Core;
using IronSarcophagus.Tank;
using Unity.Netcode;
using UnityEngine;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// 적 유닛이 발사하는 투사체 공통 로직.
    /// Rigidbody 기반으로 이동하며 TankStatus에 데미지를 입힌다.
    ///
    /// 프리팹 필수 설정:
    ///   Rigidbody  : IsKinematic=false, Collision Detection=Continuous
    ///   Collider   : Is Trigger=false (구형 또는 캡슐 권장)
    ///   useGravity : AT로켓=false (직선), 전차포=true (포물선)
    ///
    /// Inspector 설정:
    ///   - Speed    : 이동 속도 (AT로켓=60, 전차포=150 권장)
    ///   - Damage   : 기본 피격 데미지 (Init()으로 런타임 재지정 가능)
    ///   - Lifetime : 최대 존재 시간(초). 이 시간 후 자동 파괴.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class EnemyProjectile : MonoBehaviour
    {
        [SerializeField] private float _speed    = 60f;
        [SerializeField] private float _damage   = 20f;
        [SerializeField] private float _lifetime = 5f;

        private Rigidbody _rb;

        /// <summary>
        /// 스폰한 Enemy에서 데미지를 런타임에 주입할 때 사용.
        /// Awake() 직후, 첫 FixedUpdate 이전에 호출해야 한다.
        /// </summary>
        public void Init(float damage) => _damage = damage;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            // Awake는 Instantiate 내부에서 동기 실행되므로 transform.forward가 이미 설정된 상태
            _rb.linearVelocity = transform.forward * _speed;

            StartCoroutine(EnableColliderDelayed());
            Destroy(gameObject, _lifetime);
        }

        /// <summary>발사 직후 0.1초간 콜라이더 비활성 → 발사한 유닛과의 즉시 충돌 방지.</summary>
        private IEnumerator EnableColliderDelayed()
        {
            var col = GetComponent<Collider>();
            if (col != null) col.enabled = false;
            yield return new WaitForSeconds(GameConst.Enemy.ProjectilePhysicsSettleDelay);
            if (col != null) col.enabled = true;
        }

        private void OnCollisionEnter(Collision collision)
        {
            // 적 유닛끼리 오발 무시 — 투사체가 통과하도록 반환
            if (collision.gameObject.TryGetComponent<EnemyBase>(out _)) return;

            // 전차 계층 구조 내 TankStatus 탐색 (자식 Collider에 맞아도 데미지 적용)
            var tank = collision.gameObject.GetComponentInParent<TankStatus>();
            if (tank != null)
            {
                // NGO 실행 중이면 Rpc, 에디터 단독 테스트면 직접 호출
                if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                    tank.TakeDamageServerRpc(_damage, TankPart.Turret);
#if UNITY_EDITOR
                else
                    tank.ApplyDamageEditor(_damage);
#endif
            }

            Destroy(gameObject);
        }

        // ─── 탄도 역산 유틸리티 ───────────────────────────────

        /// <summary>
        /// 중력을 고려한 발사 방향을 역산한다 (저각 해 선택).
        /// useGravity=true인 Rigidbody 투사체가 낙차를 가지면서도 타겟을 먼쳐야 할 때 사용.
        /// 사정 거리 초과 시 false 반환 → 호출에서 직선 조준으로 폴백.
        /// </summary>
        /// <param name="muzzlePos">포구 위치</param>
        /// <param name="targetPos">맞혀야 할 반주어</param>
        /// <param name="speed">투사체 초속 (m/s)</param>
        /// <param name="launchDir">연산된 발사 방향 (실패 시 zero vector)</param>
        /// <returns>탄도 역산 성공 여부</returns>
        public static bool TryCalculateLaunchDir(
            Vector3 muzzlePos, Vector3 targetPos, float speed,
            out Vector3 launchDir)
        {
            Vector3 delta  = targetPos - muzzlePos;
            float   dy     = delta.y;
            Vector3 deltaH = new Vector3(delta.x, 0f, delta.z);
            float   R      = deltaH.magnitude;
            float   g      = -Physics.gravity.y;   // 양수값 (9.81)
            float   v2     = speed * speed;

            // 판별식: v^4 - g*(g*R^2 + 2*dy*v^2)
            float discriminant = v2 * v2 - g * (g * R * R + 2f * dy * v2);
            if (discriminant < 0f)
            {
                launchDir = Vector3.zero;
                return false;   // 사정 거리 초과
            }

            // 저각 해: tanθ = (v² - sqrt(...)) / (g*R)
            float tanTheta = (v2 - Mathf.Sqrt(discriminant)) / (g * R);
            float angle    = Mathf.Atan(tanTheta);   // 라디안

            // 수평 방향 + 주았진 각도
            Vector3 horizontal = deltaH.normalized;
            launchDir = (horizontal * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle)).normalized;
            return true;
        }
    }
}
