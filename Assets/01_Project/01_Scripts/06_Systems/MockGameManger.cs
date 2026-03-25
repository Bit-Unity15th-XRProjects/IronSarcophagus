using System;
using System.Collections;
using Unity.Services.Core;
using Unity.Services.Authentication;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Netcode;

namespace IronSarcophagus.Systems
{
    public class MockGameManager : MonoBehaviour
    {
        public GameState State { get; private set; }

        // 현재 활성화된 비-Boot 씬
        private Scene _activeScene;

        private async void Start()
        {
            // Boot 씬 보존: NGO 기본값(Single)은 클라이언트 접속 시 모든 씬을 언로드하므로
            // Additive로 변경해 Boot 씬을 유지하고 SynchronizeNetworkObjectScene 오류를 방지
            NetworkManager.Singleton.OnClientStarted += SetAdditiveSceneSync;
            NetworkManager.Singleton.OnServerStarted += SetAdditiveSceneSync;

            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                try
                {
                    await UnityServices.InitializeAsync();
                }
                catch (Exception ex)
                {
                    Debug.LogError($"초기화 실패. {ex.Message}");
                }
            }

            StartCoroutine(Workflow());
        }

        // Host에서만 설정하면 NGO가 Synchronize 이벤트에 담아 클라이언트에 자동 전파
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
                            // 01_Title 언로드 후 Host가 NGO 통해 03_Game Additive 로드
                            yield return UnloadActive();

                            if (NetworkManager.Singleton.IsHost)
                                NetworkManager.Singleton.SceneManager.LoadScene("03_Game", LoadSceneMode.Additive);

                            State = GameState.InLobby;
                        }
                        break;

                    case GameState.InLobby:
                        {
                            // 03_Game 로드 완료 감지
                            if (!_activeScene.IsValid())
                            {
                                Scene game = SceneManager.GetSceneByName("03_Game");
                                if (game.isLoaded)
                                {
                                    _activeScene = game;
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

        public void StartGame()
        {
            State = GameState.Connected;
        }
    }
}
