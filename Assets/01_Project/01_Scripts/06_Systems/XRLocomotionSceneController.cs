using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;

namespace IronSarcophagus.Systems
{
    /// <summary>
    /// Boot씬에 배치.
    /// - Game씬(03_Game) 진입 시 XROrigin의 이동(Move) 기능을 비활성화하고, 다른 씬에서는 복원한다.
    /// - 다른 스크립트(TankDriver, AimController 등)가 Locomotion을 복원할 때
    ///   씬 정책을 확인할 수 있도록 static 프로퍼티를 제공한다.
    /// </summary>
    public class XRLocomotionSceneController : MonoBehaviour
    {
        [SerializeField] private XROrigin _xrOrigin;

        private const string GameSceneName = "03_Game";

        /// <summary>현재 씬에서 ContinuousMoveProvider 허용 여부. 다른 스크립트가 참조.</summary>
        public static bool IsMoveAllowed { get; private set; } = true;

        private void Awake()
        {
            if (_xrOrigin == null)
                _xrOrigin = FindFirstObjectByType<XROrigin>();
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded   += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded   -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
        }

        private void Start()
        {
            if (_xrOrigin == null)
                _xrOrigin = FindFirstObjectByType<XROrigin>();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == GameSceneName)
            {
                IsMoveAllowed = false;
                SetMoveEnabled(false);
            }
        }

        private void OnSceneUnloaded(Scene scene)
        {
            if (scene.name == GameSceneName)
            {
                IsMoveAllowed = true;
                SetMoveEnabled(true);
            }
        }

        private void SetMoveEnabled(bool enabled)
        {
            if (_xrOrigin == null)
                _xrOrigin = FindFirstObjectByType<XROrigin>();
            if (_xrOrigin == null) return;

            foreach (var p in _xrOrigin.GetComponentsInChildren<ContinuousMoveProvider>(includeInactive: true))
                p.enabled = enabled;
        }
    }
}
