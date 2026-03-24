using UnityEngine;
using Unity.Services.Authentication;
using Unity.Services.Core;
using System.Threading.Tasks;
using System;
using UnityEngine.UI;

namespace IronSarcophagus.Netowork
{
    public class AuthUI : MonoBehaviour
    {
        [SerializeField] Button _confirm;
        [SerializeField] GameObject _successAlert;
        [SerializeField] GameObject _failureAlert;

        void Start()
        {
            _confirm.onClick.AddListener(Authenticate);
        }


        public async void Authenticate()
        {
            bool result = await AuthenticateAsync();

            if (result)
            {
                _successAlert.SetActive(true);
            }
            else
            {
                _failureAlert.SetActive(true);
            }
        }

        private async Task<bool> AuthenticateAsync()
        {
            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                try
                {
                    await UnityServices.InitializeAsync();
                }
                catch (Exception ex)
                {
                    Debug.LogError($"서비스 초기화 실패: {ex.Message}");
                    return false;
                }
            }

            if (!AuthenticationService.Instance.IsAuthorized)
            {
                try
                {
                    await AuthenticationService.Instance.SignInAnonymouslyAsync();
                }
                catch (AuthenticationException ex)
                {
                    Debug.LogError($"인증 실패: {ex.ErrorCode} {ex.Message}");
                    return false;
                }
                catch (RequestFailedException ex)
                {
                    Debug.LogError($"인증 실패: {ex.ErrorCode} {ex.Message}");
                    return false;
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                    return false;
                }
            }

            Debug.Log($"인증 성공 PlayerId : {AuthenticationService.Instance.PlayerId}");
            return true;
        }
    }
}