using System.Collections.Generic;
using IronSarcophagus.Core;
using UnityEngine;
using UnityEngine.Pool;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 투사체 타입별 오브젝트 풀을 통합 관리하는 싱글톤.
    ///
    /// 사용법:
    ///   ProjectilePoolManager.Instance.Get(ProjectileType.EnemyTankShell, pos, rot, vel);
    ///
    /// 씬 세팅:
    ///   씬에 하나의 오브젝트에 이 컴포넌트를 붙이고
    ///   Inspector의 Configs 배열에 타입별 프리팹과 용량을 설정한다.
    ///   프리팹에는 반드시 PooledProjectile 컴포넌트가 있어야 한다.
    /// </summary>
    public class ProjectilePoolManager : MonoBehaviour
    {
        public static ProjectilePoolManager Instance { get; private set; }

        [System.Serializable]
        private class PoolConfig
        {
            public ProjectileType Type;
            public GameObject     Prefab;
            public int            DefaultCapacity = 5;
            public int            MaxSize         = 10;
        }

        [SerializeField] private PoolConfig[] _configs;

        private Dictionary<ProjectileType, ObjectPool<GameObject>> _pools;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            InitPools();
        }

        private void InitPools()
        {
            _pools = new Dictionary<ProjectileType, ObjectPool<GameObject>>(_configs.Length);
            foreach (var cfg in _configs)
            {
                var c = cfg; // 람다 캡처용 로컬 복사
                _pools[c.Type] = new ObjectPool<GameObject>(
                    createFunc: () =>
                    {
                        var go = Instantiate(c.Prefab, transform);
                        go.GetComponent<PooledProjectile>().SetType(c.Type);
                        go.SetActive(false);
                        return go;
                    },
                    actionOnGet:     go => { go.transform.SetParent(null); go.SetActive(true); },
                    actionOnRelease: go => { go.SetActive(false); go.transform.SetParent(transform); },
                    actionOnDestroy: go => Destroy(go),
                    defaultCapacity: c.DefaultCapacity,
                    maxSize:         c.MaxSize
                );
            }
        }

        /// <summary>풀에서 투사체를 꺼내 위치/방향/속도를 초기화한다.</summary>
        public GameObject Get(ProjectileType type, Vector3 position, Quaternion rotation, Vector3 velocity)
        {
            if (!_pools.TryGetValue(type, out var pool))
            {
                Debug.LogWarning($"[ProjectilePoolManager] '{type}' 풀이 등록되지 않았습니다.");
                return null;
            }

            var go = pool.Get();
            go.transform.SetPositionAndRotation(position, rotation);

            if (go.TryGetComponent<Rigidbody>(out var rb))
            {
                rb.linearVelocity  = velocity;
                rb.angularVelocity = Vector3.zero;
            }

            return go;
        }

        public void Release(ProjectileType type, GameObject go)
        {
            if (_pools.TryGetValue(type, out var pool))
                pool.Release(go);
        }
    }
}
