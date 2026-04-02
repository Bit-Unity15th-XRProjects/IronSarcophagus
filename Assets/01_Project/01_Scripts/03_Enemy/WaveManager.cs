using System;
using System.Collections;
using IronSarcophagus.Core;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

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
            [Header("스폰 높이 오프셋")]
            [Tooltip("보병 스폰 시 Y축 추가 높이")]
            public float infantryHeightOffset    = 0f;
            [Tooltip("경차량 스폰 시 Y축 추가 높이")]
            public float lightVehicleHeightOffset = 0.5f;
            [Tooltip("전차 스폰 시 Y축 추가 높이")]
            public float tankHeightOffset         = 0.5f;
        }

        [Header("웨이브 설정")]
        [SerializeField] private WaveData[] _waves;

        [Header("스폰 설정")]
        [SerializeField] private Transform[] _spawnPoints;
        [SerializeField] private Transform   _playerTank;   // EnemyBase.SetTarget()으로 주입
        [Tooltip("스폰 포인트 기준 XZ 랜덤 오프셋 반경. 같은 포인트에 뭉치지 않도록.")]
        [SerializeField] private float _spawnJitterRadius = 3f;

        /// <summary>웨이브 시작 시 발행. 매개변수: 현재 웨이브 인덱스 (0부터).</summary>
        public event Action<int> OnWaveStarted;
        /// <summary>적 1마리 사망 시 발행. 매개변수: 현재 생존 적 수.</summary>
        public event Action<int> OnAliveCountChanged;
        /// <summary>모든 웨이브 클리어 시 발행. GameManager가 구독하여 승리 판정.</summary>
        public event Action OnAllWavesCleared;

        private int _currentWave = -1;
        private int _aliveCount;

        // 셔플 순환용
        private Transform[] _shuffledPoints;
        private int         _spawnIndex;

#if UNITY_EDITOR
        [Header("테스트 전용")]
        [SerializeField] private Button _testStartButton;

        private void Start()
        {
            if (_testStartButton != null)
                _testStartButton.onClick.AddListener(TestStartWave0);
        }

        private void TestStartWave0()
        {
            _currentWave = -1;
            _aliveCount  = 0;
            StartNextWave();
        }
#endif

        public override void OnNetworkSpawn() { }

        /// <summary>서버에서 웨이브를 시작한다. AnnihilationGameMode 등 모드 컨트롤러가 호출.</summary>
        public void StartGame()
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer) return;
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

        // ─── 셔플 순환 헬퍼 ───────────────────────────────────────

        /// <summary>스폰 포인트 배열을 Fisher-Yates 알고리즘으로 셔플.</summary>
        private void ShuffleSpawnPoints()
        {
            _shuffledPoints = (Transform[])_spawnPoints.Clone();
            for (int i = _shuffledPoints.Length - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (_shuffledPoints[i], _shuffledPoints[j]) = (_shuffledPoints[j], _shuffledPoints[i]);
            }
            _spawnIndex = 0;
        }

        /// <summary>순서대로 포인트를 반환. 모두 소진하면 다시 셔플.</summary>
        private Transform NextSpawnPoint()
        {
            if (_shuffledPoints == null || _spawnIndex >= _shuffledPoints.Length)
                ShuffleSpawnPoints();
            return _shuffledPoints[_spawnIndex++];
        }

        // ─────────────────────────────────────────────────────────

        private IEnumerator SpawnWave(WaveData wave)
        {
            // 스폰 전에 총 예정 수를 미리 설정해 broadcast
            // → UI가 즉시 초기 카운트를 표시하고, 스폰 도중 적이 죽어도 0이 되지 않음 (Race Condition 방지)
            _aliveCount = wave.infantryPrefabs.Length
                        + wave.lightVehiclePrefabs.Length
                        + wave.tankPrefabs.Length;
            OnAliveCountChanged?.Invoke(_aliveCount);
            ShuffleSpawnPoints();   // 웨이브 시작마다 순서 재셔플

            foreach (var prefab in wave.infantryPrefabs)
            {
                SpawnEnemy(prefab, wave.infantryHeightOffset);
                yield return new WaitForSeconds(wave.spawnInterval);
            }
            foreach (var prefab in wave.lightVehiclePrefabs)
            {
                SpawnEnemy(prefab, wave.lightVehicleHeightOffset);
                yield return new WaitForSeconds(wave.spawnInterval);
            }
            foreach (var prefab in wave.tankPrefabs)
            {
                SpawnEnemy(prefab, wave.tankHeightOffset);
                yield return new WaitForSeconds(wave.spawnInterval);
            }
        }

        private void SpawnEnemy(GameObject prefab, float heightOffset = 0f)
        {
            if (_spawnPoints == null || _spawnPoints.Length == 0)
            {
                Debug.LogWarning("[WaveManager] 스폰 포인트가 설정되지 않았습니다.");
                return;
            }

            Transform spawnPoint = NextSpawnPoint();

            // XZ 지터: 포인트 기준 반경 내 랜덤 오프셋 → 같은 포인트 연속 스폰 시 물리 충돌 방지
            Vector2 jitter2D  = UnityEngine.Random.insideUnitCircle * _spawnJitterRadius;
            Vector3 spawnPos  = spawnPoint.position
                              + new Vector3(jitter2D.x, heightOffset, jitter2D.y);
            var go = Instantiate(prefab, spawnPos, spawnPoint.rotation);

            // NavMesh 위에 강제 snap
            // baseOffset = heightOffset : 에이전트 발끝을 NavMesh에 붙이면서
            //   피벗을 heightOffset만큼 위로 올려 차체가 지면에 박히는 문제를 방지
            // SamplePosition은 XZ 지터가 적용된 지면 기준으로 탐색
            if (go.TryGetComponent<UnityEngine.AI.NavMeshAgent>(out var agent))
            {
                Vector3 searchPos = new Vector3(spawnPos.x, spawnPoint.position.y, spawnPos.z);
                if (UnityEngine.AI.NavMesh.SamplePosition(searchPos, out var hit, GameConst.Enemy.NavMeshSampleRadius, UnityEngine.AI.NavMesh.AllAreas))
                {
                    agent.baseOffset = heightOffset;   // 피벗 → NavMesh 표면 간 수직 오프셋
                    agent.Warp(hit.position);           // XZ snap + baseOffset 반영 위치로 이동
                }
            }

            var netObj = go.GetComponent<NetworkObject>();
            // NGO가 실행 중일 때만 Spawn — 에디터 단독 테스트 시 EnemyBase.Start()가 대신 초기화
            if (netObj != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                netObj.Spawn();

            if (go.TryGetComponent<EnemyBase>(out var enemy))
            {
                enemy.SetTarget(_playerTank);
                enemy.OnDied += HandleEnemyDied;
            }
            else
            {
                // EnemyBase가 없으면 죽음 이벤트를 받을 수 없으므로 미리 설정한 카운트에서 제외
                _aliveCount--;
                OnAliveCountChanged?.Invoke(_aliveCount);
                Debug.LogWarning($"[WaveManager] {prefab.name}에 EnemyBase가 없습니다. 카운트에서 제외합니다.");
            }
        }

        private void HandleEnemyDied()
        {
            _aliveCount--;
            OnAliveCountChanged?.Invoke(_aliveCount);
            if (_aliveCount <= 0)
                StartNextWave();
        }
    }
}
