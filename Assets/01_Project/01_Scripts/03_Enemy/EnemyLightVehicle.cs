using System.Collections;
using IronSarcophagus.Core;
using Unity.Netcode;
using UnityEngine;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// 적 경차량 (병력 수송).
    ///
    /// 흐름: Moving → Unloading → Done
    ///   Moving   : NavMesh로 플레이어 전차 방향 이동
    ///   Unloading: _arrivalDistance 도달 시 보병을 _unloadInterval 간격으로 하차
    ///   Done     : 모든 보병 하차 후 차량은 후퇴 or 정지
    ///
    /// 일망타진 조건:
    ///   Unloading 시작 전 파괴 → 보병 전원 스폰되지 않음
    ///   Unloading 중 파괴      → 남은 보병은 스폰 취소
    ///
    /// Inspector 설정:
    ///   - Infantry Prefabs  : EnemyInfantry가 붙은 NetworkObject 프리팹 배열
    ///   - Arrival Distance  : 하차 시작 거리 (15~20 권장)
    ///   - Unload Interval   : 보병 하차 간격 (1~2초 권장)
    /// </summary>
    public class EnemyLightVehicle : EnemyBase
    {
        [Header("수송 설정")]
        [SerializeField] private GameObject[] _infantryPrefabs;
        [SerializeField] private float _arrivalDistance = 15f;
        [SerializeField] private float _unloadInterval  = 1.5f;

        private enum State { Moving, Unloading, Done }
        private State _state = State.Moving;

        protected override void OnServerSpawn()
        {
            StartCoroutine(AILoop());
        }

        private void OnDrawGizmos()
        {
            // 하차 거리 (초록)
            Gizmos.color = new Color(0f, 1f, 0.3f, 0.3f);
            Gizmos.DrawWireSphere(transform.position, _arrivalDistance);

            // 타겟 방향선 (하늘색)
            if (_target != null)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(transform.position + Vector3.up, _target.position);
            }
        }

        private IEnumerator AILoop()
        {
            while (!IsDead && _state == State.Moving)
            {
                if (_target == null) { yield return null; continue; }

                // 씬뷰 런타임 시각화
                Debug.DrawLine(transform.position + Vector3.up, _target.position, Color.cyan);

                _agent.SetDestination(_target.position);

                if (Vector3.Distance(transform.position, _target.position) <= _arrivalDistance)
                {
                    _agent.isStopped = true;
                    _state = State.Unloading;
                    yield return StartCoroutine(UnloadInfantry());
                }

                yield return null;
            }
        }

        private IEnumerator UnloadInfantry()
        {
            foreach (var prefab in _infantryPrefabs)
            {
                if (IsDead) yield break;  // 하차 도중 파괴 → 즉시 중단

                Vector3 spawnPos = transform.position
                                 + transform.right * GameConst.Enemy.InfantrySpawnRightOffset
                                 + Vector3.up      * GameConst.Enemy.InfantrySpawnUpOffset;

                var go     = Instantiate(prefab, spawnPos, Quaternion.identity);
                var netObj = go.GetComponent<NetworkObject>();
                netObj?.Spawn();

                if (go.TryGetComponent<EnemyBase>(out var enemy))
                    enemy.SetTarget(_target);

                yield return new WaitForSeconds(_unloadInterval);
            }

            _state = State.Done;
        }

        protected override void Die()
        {
            _state = State.Done;    // 하차 코루틴 IsDead 체크로 자동 중단
            base.Die();
        }
    }
}
