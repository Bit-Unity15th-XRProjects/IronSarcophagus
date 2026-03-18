namespace IronSarcophagus.Core
{
    /// <summary>
    /// 프로젝트 전역 상수 모음.
    /// SerializeField로 인스펙터에서 조정 가능한 값은 여기에 두지 않습니다.
    /// 코드에 직접 박힌 매직 넘버만 관리합니다.
    /// </summary>
    public static class GameConst
    {
        // ─── 전차 ──────────────────────────────────────────────────
        public static class Tank
        {
            /// <summary>
            /// 스폰 시 최대 체력에서 차감하는 초기 손상량.
            /// 전차는 항상 최대 체력보다 낮은 상태로 시작합니다.
            /// TankStatus.OnNetworkSpawn() 에서 사용.
            /// </summary>
            public const float InitialHPPenalty = 20f;
        }

        // ─── 탄약 ──────────────────────────────────────────────────
        public static class Ammo
        {
            /// <summary>
            /// 탄 박스 잔탄 소진 후 Despawn까지 대기 시간(초).
            /// AmmoPack.NotifyFired() 에서 사용.
            /// </summary>
            public const float EmptyBoxDespawnDelay = 1f;
        }

        // ─── 적 AI ─────────────────────────────────────────────────
        public static class Enemy
        {
            /// <summary>
            /// 투사체 스폰 직후 물리 안정화 대기 시간(초).
            /// EnemyProjectile 초기화 코루틴에서 사용.
            /// </summary>
            public const float ProjectilePhysicsSettleDelay = 0.1f;
        }

        // ─── 디버그 ────────────────────────────────────────────────
        public static class Debug
        {
            /// <summary>
            /// 에디터 디버그 장전 시 HUD에 표시할 더미 잔탄 수.
            /// 실제 AmmoPack 없이 무한 탄으로 테스트할 때 사용.
            /// BarrelLoader.DebugLoadAmmo() 에서 사용.
            /// </summary>
            public const int DebugAmmoCount = int.MaxValue;
        }
    }
}
