using IronSarcophagus.Core;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IronSarcophagus.Systems
{
    /// <summary>
    /// Boot씬에 배치. 씬이 Additive로 로드될 때마다 ISpawnPoint를 찾아 XROrigin을 이동시킨다.
    /// Boot씬은 언로드되지 않으므로 DontDestroyOnLoad 불필요.
    /// </summary>
    public class PlayerTeleporter : MonoBehaviour
    {
        [SerializeField] private XROrigin _xrOrigin;

        private void OnEnable()  => SceneManager.sceneLoaded += OnSceneLoaded;
        private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Additive) return;

            ISpawnPoint spawnPoint = FindSpawnPoint(scene);
            if (spawnPoint == null) return;

            // XROrigin을 직접 이동하면 카메라의 로컬 오프셋이 무시된다.
            // MoveCameraToWorldLocation: 카메라가 목표 위치에 오도록 XROrigin을 역산 이동.
            // MatchOriginUpCameraForward: XROrigin을 회전시켜 카메라 forward를 목표 방향에 맞춤.
            _xrOrigin.MoveCameraToWorldLocation(spawnPoint.SpawnPosition);
            _xrOrigin.MatchOriginUpCameraForward(Vector3.up, spawnPoint.SpawnRotation * Vector3.forward);

            Debug.Log($"[PlayerTeleporter] XROrigin → {spawnPoint.SpawnPosition} ({scene.name})");
        }

        private static ISpawnPoint FindSpawnPoint(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb is ISpawnPoint sp)
                        return sp;
                }
            }
            return null;
        }
    }
}
