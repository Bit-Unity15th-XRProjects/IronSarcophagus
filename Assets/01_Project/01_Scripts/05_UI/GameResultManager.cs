// ============================================================
// GameResultManager — 게임오버 조건 감지 및 결과 UI 표시
//
// [셋업]
//   03_Game 씬의 빈 GameObject에 부착
//   Inspector 연결
//     Tank Status : 플레이어 전차의 TankStatus 컴포넌트
//     Result UI   : GameResultUI 컴포넌트
//
// [게임클리어]
//   게임클리어 로직은 별도 담당. GameResultUI.ShowGameClear()를 직접 호출하면 됩니다.
//
// [네트워크 동작]
//   서버에서 TankStatus.OnDestroyed 감지 → RPC로 모든 클라이언트에 게임오버 전파
// ============================================================

using IronSarcophagus.Tank;
using Unity.Netcode;
using UnityEngine;

namespace IronSarcophagus.UI
{
    public class GameResultManager : NetworkBehaviour
    {
        [SerializeField] private TankStatus _tankStatus;
        [SerializeField] private GameResultUI _resultUI;

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;

            if (_tankStatus != null)
                _tankStatus.OnDestroyed += HandleTankDestroyed;
        }

        public override void OnNetworkDespawn()
        {
            if (!IsServer) return;
            if (_tankStatus != null)
                _tankStatus.OnDestroyed -= HandleTankDestroyed;
        }

        private void HandleTankDestroyed() => ShowGameOverRpc();

        [Rpc(SendTo.ClientsAndHost)]
        private void ShowGameOverRpc()
        {
            _resultUI?.ShowGameOver();
        }
    }
}
