// ============================================================
// GameModeSelectUI — 게임 모드 선택 UI (02_Lobby 씬)
//
// [셋업]
//   02_Lobby 씬의 Canvas에 배치
//   Inspector 연결
//     Annihilation Button : 섬멸전 버튼 GameObject (비-Host 시 자동 비활성화)
//     Waiting Text        : "호스트가 모드를 선택 중입니다..." TMP_Text (비-Host 시 표시)
//
// [버튼 연결 (Inspector OnClick)]
//   섬멸전 버튼 → OnAnnihilationClicked()
//
// [동작]
//   Host   : 모드 버튼 활성화, 대기 텍스트 숨김
//   비-Host : 모드 버튼 비활성화, 대기 텍스트 표시
//   버튼 클릭 → GameManager.SelectMode() → 전 클라이언트 03_Game 이동
// ============================================================

using IronSarcophagus.Systems;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace IronSarcophagus.UI
{
    public class GameModeSelectUI : MonoBehaviour
    {
        [SerializeField] private GameObject _annihilationButton;
        [SerializeField] private TMP_Text   _waitingText;

        private GameManager _gameManager;

        private void Start()
        {
            _gameManager = FindFirstObjectByType<GameManager>();

            bool isHost = NetworkManager.Singleton != null && NetworkManager.Singleton.IsHost;

            if (_annihilationButton != null)
            {
                _annihilationButton.SetActive(isHost);

                var btn = _annihilationButton.GetComponent<Button>();
                if (btn != null)
                    btn.onClick.AddListener(OnAnnihilationClicked);
            }

            if (_waitingText != null)
                _waitingText.gameObject.SetActive(!isHost);
        }

        // ─── 버튼 콜백 ───────────────────────────────────────────

        /// <summary>섬멸전 버튼 — Inspector OnClick에 연결.</summary>
        public void OnAnnihilationClicked()
        {
            Debug.Log($"[GameModeSelectUI] _gameManager == null : [{_gameManager == null}]");
            if (_gameManager != null) _gameManager.SelectMode(GameMode.Annihilation);
        }
    }
}
