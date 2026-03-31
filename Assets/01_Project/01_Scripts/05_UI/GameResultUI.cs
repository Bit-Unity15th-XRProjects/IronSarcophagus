// ============================================================
// GameResultUI — 게임오버 / 게임클리어 결과 패널 및 버튼 처리
//
// [셋업]
//   03_Game 씬의 Canvas에 배치
//   Inspector 연결
//     Game Over Panel  : 게임오버 패널 GameObject
//     Game Clear Panel : 게임클리어 패널 GameObject
//
// [버튼 연결 (Inspector OnClick)]
//   재시작 버튼  → OnRestartClicked()
//   메인메뉴 버튼 → OnMainMenuClicked()
//
// [주의]
//   재시작은 Host만 가능. 비-Host 클라이언트의 재시작 버튼은
//   비활성화하거나 "Host 대기 중" 안내 텍스트로 대체 권장.
// ============================================================

using IronSarcophagus.Gameplay;
using IronSarcophagus.Systems;
using TMPro;
using Unity.Netcode;
using UnityEngine;

namespace IronSarcophagus.UI
{
    public class GameResultUI : MonoBehaviour
    {
        [SerializeField] private GameObject _gameOverPanel;
        [SerializeField] private GameObject _gameClearPanel;
        [SerializeField] private TMP_Text   _enemyCountText;

        private GameManager _gameManager;

        private void Awake()
        {
            _gameManager = FindFirstObjectByType<GameManager>();

            if (_gameOverPanel  != null) _gameOverPanel.SetActive(false);
            if (_gameClearPanel != null) _gameClearPanel.SetActive(false);
        }

        private void OnEnable()
        {
            AnnihilationGameMode.OnEnemyCountChanged += HandleEnemyCountChanged;
            AnnihilationGameMode.OnGameClear         += ShowGameClear;
        }

        private void OnDisable()
        {
            AnnihilationGameMode.OnEnemyCountChanged -= HandleEnemyCountChanged;
            AnnihilationGameMode.OnGameClear         -= ShowGameClear;
        }

        private void HandleEnemyCountChanged(int count)
        {
            if (_enemyCountText != null)
                _enemyCountText.text = $"Enemy Count: {count}";
        }

        public void ShowGameOver()
        {
            if (_gameOverPanel != null) _gameOverPanel.SetActive(true);
        }

        public void ShowGameClear()
        {
            if (_gameClearPanel != null) _gameClearPanel.SetActive(true);
        }

        // ─── 버튼 콜백 ───────────────────────────────────────────

        /// <summary>재시작 버튼 — Host만 동작. Inspector OnClick에 연결.</summary>
        public void OnRestartClicked()
        {
            _gameManager?.RestartGame();
        }

        /// <summary>메인메뉴 버튼 — 로컬 클라이언트가 세션을 나간다. Inspector OnClick에 연결.</summary>
        public void OnMainMenuClicked()
        {
            _gameManager?.ReturnToTitle();
        }
    }
}
