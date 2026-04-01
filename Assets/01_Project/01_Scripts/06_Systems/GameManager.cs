using System;
using System.Collections;
using Unity.Services.Core;
using Unity.Services.Authentication;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Netcode;

namespace IronSarcophagus.Systems
{
    public enum GameState
    {
        None,
        Authenticating,
        Authenticated,
        Connecting,
        ModeSelecting,    // 세션 생성 후 게임 모드 선택 대기
        Lobby,            // 세션 참가 직후 → Lobby 씬 로드 요청
        InLobby,          // Lobby 씬 안에서 플레이어가 대기 중
        Connected,
        InGameInitializing,
        InGameInitialized,
        InGamePlaying
    }

    public class GameManager : MonoBehaviour
    {
        public static GameMode SelectedMode { get; private set; }

        public GameState State { get; private set; }

        // 현재 활성화된 비-Boot 씬 (Additive로 로드된 씬)
        private Scene _activeScene;

        private async void Start()
        {
            // Boot 씬 보존: NGO 기본값(Single)은 클라이언트 접속 시 모든 씬을 언로드하므로
            // Additive로 변경해 Boot 씬을 유지하고 SynchronizeNetworkObjectScene 오류를 방지
            NetworkManager.Singleton.OnClientStarted += SetAdditiveSceneSync;
            NetworkManager.Singleton.OnServerStarted += SetAdditiveSceneSync;

            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                try { await UnityServices.InitializeAsync(); }
                catch (Exception ex) { Debug.LogError($"초기화 실패. {ex.Message}"); }
            }

            StartCoroutine(Workflow());
        }

        private void SetAdditiveSceneSync()
        {
            if (NetworkManager.Singleton.IsServer)
                NetworkManager.Singleton.SceneManager.SetClientSynchronizationMode(LoadSceneMode.Additive);
        }

        IEnumerator Workflow()
        {
            while (true)
            {
                switch (State)
                {
                    case GameState.None:
                        {
                            yield return LoadLocal("01_Title");
                            State = GameState.Authenticating;
                        }
                        break;

                    case GameState.Authenticating:
                        {
                            if (AuthenticationService.Instance.IsSignedIn)
                                State = GameState.Authenticated;
                        }
                        break;

                    case GameState.Authenticated:
                        {
                            State = GameState.Connecting;
                        }
                        break;

                    case GameState.Connecting:
                        {
                            if (SessionBlackboard.CurrentSession != null)
                                State = GameState.Lobby;
                        }
                        break;

                    case GameState.Lobby:
                        {
                            // 모든 클라이언트: 01_Title 언로드 후 NGO가 02_Lobby를 Additive 로드
                            yield return UnloadActive();

                            if (NetworkManager.Singleton.IsHost)
                                NetworkManager.Singleton.SceneManager.LoadScene("02_Lobby", LoadSceneMode.Additive);

                            State = GameState.InLobby;
                        }
                        break;

                    case GameState.InLobby:
                        {
                            // 02_Lobby 로드 완료 감지 (NGO가 모든 클라이언트에 동기화)
                            if (!_activeScene.IsValid())
                            {
                                Scene lobby = SceneManager.GetSceneByName("02_Lobby");
                                if (lobby.isLoaded)
                                {
                                    _activeScene = lobby;
                                    SceneManager.SetActiveScene(_activeScene);
                                }
                            }

                            // 세션 끊김 → NGO 종료 후 01_Title 복귀
                            if (SessionBlackboard.CurrentSession == null
                                || !SessionBlackboard.CurrentSession.IsMember)
                            {
                                if (NetworkManager.Singleton != null)
                                NetworkManager.Singleton.Shutdown();
                                yield return null; // Shutdown 대기

                                yield return UnloadActive();
                                yield return LoadLocal("01_Title");

                                SessionBlackboard.CurrentSession = null;
                                State = GameState.Connecting;
                            }
                        }
                        break;

                    case GameState.Connected:
                        {
                            // Host가 03_Game을 Additive 로드 → NGO가 모든 클라이언트에 동기화
                            if (NetworkManager.Singleton.IsHost)
                                NetworkManager.Singleton.SceneManager.LoadScene("11_Temp_LJY", LoadSceneMode.Additive);

                            State = GameState.InGameInitializing;
                        }
                        break;

                    case GameState.InGameInitializing:
                        {
                            Scene game = SceneManager.GetSceneByName("11_Temp_LJY");
                            if (game.isLoaded)
                            {
                                // 03_Game 로드 완료 후 02_Lobby 언로드 (Host가 NGO 통해 처리 → 모든 클라이언트 동기화)
                                if (NetworkManager.Singleton.IsHost && _activeScene.IsValid() && _activeScene.isLoaded)
                                    NetworkManager.Singleton.SceneManager.UnloadScene(_activeScene);

                                _activeScene = game;
                                SceneManager.SetActiveScene(_activeScene);
                                State = GameState.InGameInitialized;
                            }
                        }
                        break;

                    case GameState.InGameInitialized:
                        {
                            State = GameState.InGamePlaying;
                        }
                        break;

                    case GameState.InGamePlaying:
                        {
                            if (SessionBlackboard.CurrentSession == null || !SessionBlackboard.CurrentSession.IsMember)
                            {
                                if (NetworkManager.Singleton != null)
                                NetworkManager.Singleton.Shutdown();
                                yield return null; // Shutdown 대기

                                yield return UnloadActive();
                                yield return LoadLocal("01_Title");

                                SessionBlackboard.CurrentSession = null;
                                State = GameState.Authenticated;
                            }
                        }
                        break;

                    default:
                        break;
                }

                yield return null;
            }
        }

        /// <summary>씬을 Additive로 로드하고 활성 씬으로 설정한다.</summary>
        private IEnumerator LoadLocal(string sceneName)
        {
            AsyncOperation op = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);
            while (!op.isDone)
            {
                Debug.Log($"{sceneName} 로딩중... {op.progress:P0}");
                yield return null;
            }
            _activeScene = SceneManager.GetSceneByName(sceneName);
            SceneManager.SetActiveScene(_activeScene);
        }

        /// <summary>현재 활성 씬을 언로드한다.</summary>
        private IEnumerator UnloadActive()
        {
            if (!_activeScene.IsValid() || !_activeScene.isLoaded)
                yield break;

            AsyncOperation op = SceneManager.UnloadSceneAsync(_activeScene);
            while (!op.isDone) yield return null;

            _activeScene = default;
        }

        public void SelectMode(GameMode mode)
        {
            if (!NetworkManager.Singleton.IsHost) return;
            SelectedMode = mode;
            State = GameState.Connected;
        }

        public void StartGame()
        {
            State = GameState.Connected;
        }

        /// <summary>
        /// 03_Game 씬을 언로드 후 재로드한다. Host만 호출 가능.
        /// 비-Host 클라이언트는 NGO SceneManager를 통해 자동으로 동기화된다.
        /// </summary>
        public void RestartGame()
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsHost) return;
            StartCoroutine(RestartRoutine());
        }

        private IEnumerator RestartRoutine()
        {
            if (_activeScene.IsValid() && _activeScene.isLoaded)
                NetworkManager.Singleton.SceneManager.UnloadScene(_activeScene);

            yield return new WaitUntil(() => !SceneManager.GetSceneByName("03_Game").isLoaded);

            NetworkManager.Singleton.SceneManager.LoadScene("03_Game", LoadSceneMode.Additive);
            State = GameState.InGameInitializing;
        }

        /// <summary>
        /// 로컬 클라이언트가 세션을 나가 타이틀로 돌아간다.
        /// SessionBlackboard를 null로 설정하면 Workflow의 InGamePlaying 분기가 자동 처리한다.
        /// </summary>
        public void ReturnToTitle()
        {
            SessionBlackboard.CurrentSession = null;
        }
    }
}
