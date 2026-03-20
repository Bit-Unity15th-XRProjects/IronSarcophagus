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
        [SerializeField] private float _moveSpeed        = 10f;
        [SerializeField] private float _retreatSpeed     = 14f;

        [Header("이탈")]
        [SerializeField] private float _retreatAngle     = 60f;
        [SerializeField] private float _turnSpeed        = 90f;
        [SerializeField] private float _despawnDistance  = 200f;

        private Vector3 _approachDir;

        // ─── 초기화 ───────────────────────────────────────────────

        protected override void OnServerSpawn()
        {
            _agent.speed = _moveSpeed;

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
            yield return StartCoroutine(Approach());
            if (IsDead) yield break;

            yield return StartCoroutine(UnloadInfantry());
            if (IsDead) yield break;

            yield return StartCoroutine(DriveAway());
        }

        // ─── 단계별 구현 ─────────────────────────────────────────

        private IEnumerator Approach()
        {
            yield break;
        }

        private IEnumerator UnloadInfantry()
        {
            yield break;
        }

        private IEnumerator DriveAway()
        {
            yield break;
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
