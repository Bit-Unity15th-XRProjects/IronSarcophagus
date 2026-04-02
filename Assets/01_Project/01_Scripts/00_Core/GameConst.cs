namespace IronSarcophagus.Core
{
    /// <summary>
    /// 프로젝트 전역 상수 모음.
    /// SerializeField로 인스펙터에서 조정 가능한 값은 여기에 두지 않습니다.
    /// 코드에 직접 박힌 매직 넘버만 관리합니다.
    /// </summary>
    public static class GameConst
    {
        // ─── 물리 ──────────────────────────────────────────────────
        public static class Physics
        {
            /// <summary>중력 가속도 (m/s²). 탄도 시뮬레이션 전반에서 사용.</summary>
            public const float Gravity = 9.81f;
        }

        // ─── 탄도 계산 ─────────────────────────────────────────────
        public static class Ballistic
        {
            /// <summary>비행 시간 계산 시 시뮬레이션 시간 스텝(초). BallisticCalc.CalculateTimeOfFlight().</summary>
            public const float FlightTimeStep = 0.02f;

            /// <summary>비행 시간 계산 최대 반복 횟수. 무한 루프 방지.</summary>
            public const int FlightMaxSteps = 500;

            /// <summary>탄도 궤적 시뮬레이션 시간 스텝(초). BallisticCalc.SimulateTrajectory().</summary>
            public const float TrajectoryTimeStep = 0.05f;

            /// <summary>탄종 미설정 시 사용하는 기본 포구 속도 폴백(m/s).</summary>
            public const float DefaultMuzzleVelocity = 200f;
        }

        // ─── 전차 ──────────────────────────────────────────────────
        public static class Tank
        {
            /// <summary>
            /// 스폰 시 최대 체력에서 차감하는 초기 손상량.
            /// 전차는 항상 최대 체력보다 낮은 상태로 시작합니다.
            /// TankStatus.OnNetworkSpawn() 에서 사용.
            /// </summary>
            public const float InitialHPPenalty = 20f;

            /// <summary>착탄 지점 주변 피격 대상 탐색 반경(m). FireSystem.ApplyHit()에서 사용.</summary>
            public const float ImpactDetectionRadius = 0.3f;

            /// <summary>
            /// 관통 실패(도탄) 시 충격파로 전달되는 데미지 배율.
            /// TankStatus.TakeDamage()에서 Hull/Turret 피격 시 관통 실패 조건에 적용.
            /// </summary>
            public const float RicochetDamageMult = 0.05f;

            /// <summary>
            /// 전방/후방 판정 dot product 임계값.
            /// dot(hitNormal, tankForward) &gt; threshold → 전방, &lt; -threshold → 후방, 그 외 → 측면
            /// </summary>
            public const float ArmorFaceDotThreshold = 0.5f;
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
            /// <summary>투사체 스폰 직후 물리 안정화 대기 시간(초). EnemyProjectile 초기화 코루틴.</summary>
            public const float ProjectilePhysicsSettleDelay = 0.1f;

            /// <summary>NavMesh.SamplePosition 탐색 반경(m). WaveManager 스폰 위치 보정.</summary>
            public const float NavMeshSampleRadius = 20f;

            /// <summary>경량 차량에서 보병 하차 시 우측 오프셋(m). EnemyLightVehicle.</summary>
            public const float InfantrySpawnRightOffset = 2f;

            /// <summary>경량 차량에서 보병 하차 시 상단 오프셋(m). EnemyLightVehicle.</summary>
            public const float InfantrySpawnUpOffset = 0.1f;

            /// <summary>대전차 보병 총구 높이 오프셋(m). 총구 포인트 미설정 시 폴백.</summary>
            public const float MuzzleHeightOffset = 1.5f;

            // ─── 적 전차 피격 판정 ─────────────────────────────────
            /// <summary>관통 실패(도탄) 시 전달되는 충격파 데미지 배율.</summary>
            public const float RicochetDamageMult = 0.1f;

            /// <summary>HEAT 탄 관통 시 유폭 발생 확률 (0~1).</summary>
            public const float HeatAmmoRackChance = 0.35f;

            /// <summary>APFSDS 탄 관통 시 유폭 발생 확률 (0~1).</summary>
            public const float ApfsdsAmmoRackChance = 0.15f;

            /// <summary>적 전차 기본 장갑 두께 (mm). Inspector에서 재설정 가능.</summary>
            public const float DefaultArmorThicknessMm = 80f;

            /// <summary>근처 착탄 시 경계 수치 즉시 증가량 (0~100 스케일).</summary>
            public const float NearImpactAwarenessBoost = 40f;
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
