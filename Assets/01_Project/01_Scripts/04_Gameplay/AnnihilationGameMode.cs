// ============================================================
// AnnihilationGameMode — 섬멸전 모드 컨트롤러
//
// [셋업]
//   03_Game 씬의 NetworkObject에 부착 (Spawn 필요)
//   Inspector 연결
//     Wave Manager : WaveManager 컴포넌트
//
// [UI 연결]
//   AnnihilationGameMode.OnEnemyCountChanged += 핸들러(int)
//   AnnihilationGameMode.OnGameClear         += 핸들러()
//   → Spawn된 NetworkObject Prefab에서 씬 UI를 SerializeField로 참조할 수 없으므로
//     static 이벤트로 전달하고, UI 컴포넌트가 직접 구독한다.
//
// [흐름]
//   GameManager.SelectedMode == Annihilation
//   → OnNetworkSpawn(Server)에서 WaveManager.StartGame() 자동 호출
//   → 적 사망마다 OnEnemyCountChanged → 전 클라이언트 UI 갱신
//   → 전멸 시 OnGameClear → 전 클라이언트 게임 클리어 처리
// ============================================================

using System;
using IronSarcophagus.Enemy;
using IronSarcophagus.Systems;
using Unity.Netcode;
using UnityEngine;

namespace IronSarcophagus.Gameplay
{
    public class AnnihilationGameMode : NetworkBehaviour
    {
        [SerializeField] private WaveManager _waveManager;

        /// <summary>전 클라이언트에서 발행. 매개변수: 현재 생존 적 수.</summary>
        public static event Action<int> OnEnemyCountChanged;
        /// <summary>전 클라이언트에서 발행. 모든 웨이브 클리어 시.</summary>
        public static event Action OnGameClear;

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            if (GameManager.SelectedMode != GameMode.Annihilation) return;

            _waveManager.OnAliveCountChanged += HandleAliveCountChanged;
            _waveManager.OnAllWavesCleared   += HandleAllWavesCleared;
            _waveManager.StartGame();
        }

        public override void OnNetworkDespawn()
        {
            if (!IsServer) return;

            _waveManager.OnAliveCountChanged -= HandleAliveCountChanged;
            _waveManager.OnAllWavesCleared   -= HandleAllWavesCleared;
        }

        // ─── 서버 이벤트 핸들러 ──────────────────────────────────

        private void HandleAliveCountChanged(int count) => UpdateEnemyCountRpc(count);

        private void HandleAllWavesCleared() => ShowGameClearRpc();

        // ─── RPC — 전 클라이언트 이벤트 발행 ─────────────────────

        [Rpc(SendTo.ClientsAndHost)]
        private void UpdateEnemyCountRpc(int count)
        {
            OnEnemyCountChanged?.Invoke(count);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ShowGameClearRpc()
        {
            OnGameClear?.Invoke();
        }
    }
}
