using UnityEngine;
using Unity.Netcode;

namespace IronSarcophagus.Network
{
    /// <summary>
    /// 플레이어 접속 시 XRRig 프리팹을 스폰한다.
    /// 서버에서만 동작.
    ///
    /// 의존 관계:
    ///   - GameNetworkManager → 씬 전환 후 OnNetworkSpawn 호출됨
    ///   - RoleSync (LJY)     → 스폰 이후 역할 배정 담당
    /// </summary>
    public class PlayerSpawner : NetworkBehaviour
    {
        [Header("스폰 설정")]
        [SerializeField] private GameObject _playerPrefab;

        [Header("초기 스폰 위치 (임시 — LJY 씬 완성 후 교체)")]
        [SerializeField] private Transform _spawnPoint;

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            NetworkManager.Singleton.OnClientConnectedCallback += OnClientConnected;
        }

        public override void OnNetworkDespawn()
        {
            if (!IsServer) return;
            NetworkManager.Singleton.OnClientConnectedCallback -= OnClientConnected;
        }

        private void OnClientConnected(ulong clientId)
        {
            GameObject player = Instantiate(
                _playerPrefab,
                _spawnPoint.position,
                _spawnPoint.rotation);
            
            //player.GetComponent<NetworkObject>().SpawnAsPlayerObject(clientId);
        }
    }
}
