using UnityEngine;
using Unity.Netcode;

namespace IronSarcophagus.Network
{
    /// <summary>
    /// 플레이어 접속 시 XRINetworkPlayer가 부착된 아바타 프리팹을 스폰한다.
    /// XRRig(XROrigin)은 씬에 그대로 두고, 아바타만 네트워크 오브젝트로 스폰.
    /// 서버에서만 동작.
    ///
    /// 의존 관계:
    ///   - GameNetworkManager → 씬 전환 후 OnNetworkSpawn 호출됨
    ///   - RoleSync (LJY)     → 스폰 이후 역할 배정 담당
    /// </summary>
    public class PlayerAvatarSpawner : NetworkBehaviour
    {
        [Header("스폰 설정")]
        [Tooltip("XRINetworkPlayer + NetworkObject가 붙은 아바타 프리팹")]
        [SerializeField] private GameObject _avatarPrefab;

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            NetworkManager.Singleton.OnClientConnectedCallback += OnClientConnected;

            // 씬 전환 시점에 이미 접속된 클라이언트(호스트 포함)는 콜백이 오지 않으므로 직접 순회
            foreach (ulong clientId in NetworkManager.Singleton.ConnectedClientsIds)
                OnClientConnected(clientId);
        }

        public override void OnNetworkDespawn()
        {
            if (!IsServer) return;
            NetworkManager.Singleton.OnClientConnectedCallback -= OnClientConnected;
        }

        private void OnClientConnected(ulong clientId)
        {
            GameObject player = Instantiate(_avatarPrefab);
            player.GetComponent<NetworkObject>().SpawnAsPlayerObject(clientId);
        }
    }
}
