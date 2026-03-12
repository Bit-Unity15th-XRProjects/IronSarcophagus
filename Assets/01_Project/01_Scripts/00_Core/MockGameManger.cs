using System;
using System.Collections;
using Unity.Services.Core;
using Unity.Services.Authentication;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.Netcode;

namespace IronSarcophagus.Core
{


    public class MockGameManager : MonoBehaviour
    {
        public GameState State { get; private set; }

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
        }

        private async void Start()
        {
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

        IEnumerator Workflow()
        {
            while (true)
            {
                switch (State)
                {
                    case GameState.None:
                        {
                            AsyncOperation op = SceneManager.LoadSceneAsync("01_Title");

                            while (!op.isDone)
                            {
                                Debug.Log($"Title 씬 로딩중 .. 진행률. {op.progress}");
                                yield return null;
                            }

                            State = GameState.Authenticating;
                        }
                        break;
                    case GameState.Authenticating:
                        {
                            if (AuthenticationService.Instance.IsSignedIn)
                            {
                                State = GameState.Authenticated;
                            }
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
                            // Host가 WaitingRoom 씬 로드 → NGO SceneManager가 모든 클라이언트에 동기화
                            if (NetworkManager.Singleton.IsHost)
                                NetworkManager.Singleton.SceneManager.LoadScene("11_Temp_LJY", LoadSceneMode.Single);

                            State = GameState.InLobby;
                        }
                        break;
                    case GameState.InLobby:
                        {
                            // 세션 끊김 → NGO 종료 후 Title 씬으로 복귀
                            if (SessionBlackboard.CurrentSession == null
                                || !SessionBlackboard.CurrentSession.IsMember)
                            {
                                if (NetworkManager.Singleton != null)
                                    NetworkManager.Singleton.Shutdown();

                                yield return null; // Shutdown 대기

                                AsyncOperation op = SceneManager.LoadSceneAsync("01_Title");
                                while (!op.isDone) { yield return null; }

                                SessionBlackboard.CurrentSession = null;
                                State = GameState.Connecting;
                            }
                            // StartGame() 호출 시 → Connected 로 전환
                        }
                        break;
                    default:
                        break;
                }

                yield return null;
            }
        }
        public void StartGame()
        {
            State = GameState.Connected;
        }
    }
}