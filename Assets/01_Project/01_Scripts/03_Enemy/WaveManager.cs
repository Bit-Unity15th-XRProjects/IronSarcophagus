using System;
using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// 웨이브 단위로 적 유닛을 스폰하고 전멸 시 다음 웨이브를 진행한다.
    /// 서버에서만 동작.
    ///
    /// 흐름: StartWave → 유닛 순서 스폰 → 전멸 감지 → NextWave
    ///
    /// Inspector 설정:
    ///   - Waves[]        : 웨이브 데이터 배열 (순서대로 진행)
    ///   - Spawn Points[] : 적 스폰 위치 (랜덤 선택)
    ///   - Player Tank    : 플레이어 전차 Transform (적 타겟으로 주입됨)
    /// </summary>
    public class WaveManager : NetworkBehaviour
    {
        [Serializable]
        public class WaveData
        {
            [Tooltip("이 웨이브에 스폰할 보병 프리팹 목록")]
            public GameObject[] infantryPrefabs;
            [Tooltip("이 웨이브에 스폰할 경차량 프리팹 목록")]
            public GameObject[] lightVehiclePrefabs;
            [Tooltip("이 웨이브에 스폰할 전차 프리팹 목록")]
            public GameObject[] tankPrefabs;
            [Tooltip("유닛 간 스폰 간격(초)")]
            public float spawnInterval = 1.5f;
        }

        [Header("웨이브 설정")]
        [SerializeField] private WaveData[] _waves;

        [Header("스폰 설정")]
        [SerializeField] private Transform[] _spawnPoints;
        [SerializeField] private Transform   _playerTank;   // EnemyBase.SetTarget()으로 주입

        /// <summary>웨이브 시작 시 발행. 매개변수: 현재 웨이브 인덱스 (0부터).</summary>
        public event Action<int> OnWaveStarted;
        /// <summary>모든 웨이브 클리어 시 발행. GameManager가 구독하여 승리 판정.</summary>
        public event Action OnAllWavesCleared;

        private int _currentWave = -1;
        private int _aliveCount;

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            StartNextWave();
        }

        private void StartNextWave()
        {
            _currentWave++;
            if (_currentWave >= _waves.Length)
            {
                OnAllWavesCleared?.Invoke();
                return;
            }
            OnWaveStarted?.Invoke(_currentWave);
            StartCoroutine(SpawnWave(_waves[_currentWave]));
        }

        private IEnumerator SpawnWave(WaveData wave)
        {
            _aliveCount = 0;

            foreach (var prefab in wave.infantryPrefabs)
            {
                SpawnEnemy(prefab);
                yield return new WaitForSeconds(wave.spawnInterval);
            }
            foreach (var prefab in wave.lightVehiclePrefabs)
            {
                SpawnEnemy(prefab);
                yield return new WaitForSeconds(wave.spawnInterval);
            }
            foreach (var prefab in wave.tankPrefabs)
            {
                SpawnEnemy(prefab);
                yield return new WaitForSeconds(wave.spawnInterval);
            }
        }

        private void SpawnEnemy(GameObject prefab)
        {
            if (_spawnPoints == null || _spawnPoints.Length == 0)
            {
                Debug.LogWarning("[WaveManager] 스폰 포인트가 설정되지 않았습니다.");
                return;
            }

            Transform spawnPoint = _spawnPoints[UnityEngine.Random.Range(0, _spawnPoints.Length)];
            var go = Instantiate(prefab, spawnPoint.position, spawnPoint.rotation);

            var netObj = go.GetComponent<NetworkObject>();
            netObj?.Spawn();

            if (go.TryGetComponent<EnemyBase>(out var enemy))
            {
                enemy.SetTarget(_playerTank);
                enemy.OnDied += HandleEnemyDied;
                _aliveCount++;
            }
        }

        private void HandleEnemyDied()
        {
            _aliveCount--;
            if (_aliveCount <= 0)
                StartNextWave();
        }
    }
}
