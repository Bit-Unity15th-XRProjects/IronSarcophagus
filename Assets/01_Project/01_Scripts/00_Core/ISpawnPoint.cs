using UnityEngine;

namespace IronSarcophagus.Core
{
    /// <summary>
    /// 씬 내 플레이어 스폰 위치를 제공하는 계약.
    /// 각 씬에서 PlayerSpawnPoint 등으로 구현한다.
    /// </summary>
    public interface ISpawnPoint
    {
        Vector3 SpawnPosition { get; }
        Quaternion SpawnRotation { get; }
    }
}
