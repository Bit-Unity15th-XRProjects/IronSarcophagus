// ============================================================
// EnemyDeathHandler — 적 사망 연출 및 Despawn 타이밍 제어
//
// [셋업]
//   1. 적 프리팹 루트에 이 컴포넌트 추가
//   2. Inspector 설정
//      Animator         : 프리팹의 Animator (없으면 스킵)
//      Death Trigger    : 사망 애니메이션 트리거 이름 (기본 "Death")
//      Death VFX Prefab : 사망 시 로컬 스폰할 VFX 프리팹 (없으면 스킵)
//      Despawn After Death : true → 연출 후 자동 Despawn
//      Despawn Delay    : Despawn까지 대기 시간 (애니메이션 길이에 맞게 조정)
//
// [네트워크 동작]
//   서버에서 EnemyBase.OnDied 감지 → PlayDeathEffectsRpc() 전파
//   VFX는 로컬 스폰 (네트워크 불필요), Despawn은 서버에서만 호출
// ============================================================

using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace IronSarcophagus.Enemy
{
    public class EnemyDeathHandler : NetworkBehaviour
    {
        [Header("Animation")]
        [SerializeField] private Animator _animator;
        [SerializeField] private string _deathTrigger = "Death";

        [Header("VFX")]
        [Tooltip("사망 시 로컬 스폰할 VFX 프리팹. 네트워크 동기화 불필요.")]
        [SerializeField] private GameObject _deathVFXPrefab;

        [Header("Despawn")]
        [Tooltip("사망 연출 완료 후 자동으로 오브젝트를 제거할지 여부")]
        [SerializeField] private bool _despawnAfterDeath = true;
        [Tooltip("Despawn까지 대기 시간(초). 애니메이션 클립 길이에 맞게 설정.")]
        [SerializeField] private float _despawnDelay = 3f;

        private EnemyBase _enemyBase;

        private void Awake()
        {
            _enemyBase = GetComponent<EnemyBase>();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            if (_enemyBase == null)
            {
                Debug.LogError($"[EnemyDeathHandler] {name}: EnemyBase 컴포넌트가 없습니다.");
                return;
            }
            _enemyBase.OnDied += HandleDied;
        }

        public override void OnNetworkDespawn()
        {
            if (_enemyBase != null)
                _enemyBase.OnDied -= HandleDied;
        }

        private void HandleDied()
        {
            PlayDeathEffectsRpc();

            if (_despawnAfterDeath)
                StartCoroutine(DespawnAfterDelay());
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void PlayDeathEffectsRpc()
        {
            if (_animator != null && !string.IsNullOrEmpty(_deathTrigger))
                _animator.SetTrigger(_deathTrigger);

            if (_deathVFXPrefab != null)
                Instantiate(_deathVFXPrefab, transform.position, Quaternion.identity);
        }

        private IEnumerator DespawnAfterDelay()
        {
            yield return new WaitForSeconds(_despawnDelay);
            if (NetworkObject.IsSpawned)
                NetworkObject.Despawn(true);
        }
    }
}
