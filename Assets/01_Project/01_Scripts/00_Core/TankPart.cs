using System;

namespace IronSarcophagus.Core
{
    /// <summary>
    /// 전차 부위 식별 플래그.
    /// 고장 여부 및 수리 대상 지정, DamageInfo의 피격 부위 지정에 함께 사용한다.
    /// TankStatus / TankPartCollider / DamageInfo 등 여러 어셈블리에서 공유하므로 Core에 정의한다.
    /// </summary>
    [Flags]
    public enum TankPart
    {
        None   = 0,
        Engine = 1 << 0,   // 엔진    — 파손 시 이동 불가 (기능 상실)
        Turret = 1 << 1,   // 포탑    — Critical: 파손 시 전차 파괴. 전방/측면/후방 방향별 장갑
        Barrel = 1 << 2,   // 포신    — 파손 시 조준 불가 (기능 상실)
        AmmoRack = 1 << 3, // 탄약고  — Critical: 파손 시 전차 파괴 (유폭). 파손 시 장전 불가
        Track  = 1 << 4,   // 궤도    — 파손 시 이동 불가 (기능 상실)
        Hull   = 1 << 5,   // 차체    — Critical: 파손 시 전차 파괴. 최고 내구도. 전방/측면/후방 방향별 장갑
    }
}
