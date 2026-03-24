using IronSarcophagus.Core;
using UnityEngine;

namespace IronSarcophagus.Systems
{
    /// <summary>
    /// 씬에 배치하는 스폰 포인트 컴포넌트.
    /// PlayerTeleporter가 씬 로드 후 이 오브젝트의 위치로 XROrigin을 이동시킨다.
    /// </summary>
    public class PlayerSpawnPoint : MonoBehaviour, ISpawnPoint
    {
        public Vector3 SpawnPosition => transform.position;
        public Quaternion SpawnRotation => transform.rotation;

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(transform.position, 0.3f);
            Gizmos.DrawRay(transform.position, transform.forward * 0.8f);
        }
#endif
    }
}
