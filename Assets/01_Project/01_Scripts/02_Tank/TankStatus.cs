using System;
using IronSarcophagus.Core;
using Unity.Netcode;
using UnityEngine;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 전차의 부위별 HP 및 고장 상태를 관리한다.
    /// NetworkBehaviour로 서버 권한으로 동기화된다.
    ///
    /// 게임 오버 조건: Turret 또는 Track 중 하나라도 HP 0 → OnDestroyed 발생
    ///
    /// 의존 관계:
    ///   - FireSystem (Gunner) → TakeDamageServerRpc() 호출
    ///   - TankRepairUI        → RepairPartServerRpc() 호출
    ///   - GunnerHUD, EnemyAI → OnPartHPChanged / OnDestroyed 구독
    /// </summary>
    public class TankStatus : NetworkBehaviour
    {
        // ─── Critical 부위 정의 ───────────────────────────────────
        /// <summary>이 중 하나라도 HP 0 → 게임 오버</summary>
        private const TankPart CriticalParts = TankPart.Turret | TankPart.Track;

        // ─── 설정값 ──────────────────────────────────────────────
        [Header("Part HP")]
        [SerializeField] private float _maxPartHP    = 50f;
        [SerializeField] private float _repairAmount =  5f;  // 1회 수리 회복량

        // ─── 네트워크 변수 ────────────────────────────────────────
        private NetworkVariable<TankPart> _breakdown = new NetworkVariable<TankPart>(
            TankPart.None,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private NetworkVariable<PartHPState> _partHP = new NetworkVariable<PartHPState>(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        // ─── 이벤트 ──────────────────────────────────────────────
        /// <summary>부위 HP가 변경될 때 전체 PartHPState 전달</summary>
        public event Action<PartHPState> OnPartHPChanged;
        /// <summary>Critical 부위(Turret / Track) HP 0 → 게임 오버</summary>
        public event Action OnDestroyed;

        // ─── 프로퍼티 ─────────────────────────────────────────────
        public float       MaxPartHP  => _maxPartHP;
        public TankPart    Breakdown  => _breakdown.Value;
        public PartHPState PartHP     => _partHP.Value;
        /// <summary>Critical 부위 중 하나라도 파손되면 true</summary>
        public bool IsDestroyed => (_breakdown.Value & CriticalParts) != TankPart.None;

        // ─── 생애주기 ─────────────────────────────────────────────
        public override void OnNetworkSpawn()
        {
            if (IsServer)
                _partHP.Value = PartHPState.Full(_maxPartHP - GameConst.Tank.InitialHPPenalty);

            _partHP.OnValueChanged += HandlePartHPChanged;

            // OnEnable이 먼저 실행된 경우를 대비해 현재 값으로 초기 갱신 강제 발생
            OnPartHPChanged?.Invoke(_partHP.Value);
        }

        public override void OnNetworkDespawn()
        {
            _partHP.OnValueChanged -= HandlePartHPChanged;
        }

        // ─── 공개 API ─────────────────────────────────────────────

        /// <summary>
        /// 지정 부위에 데미지를 적용한다.
        /// 부위 HP가 0이 되면 Breakdown 플래그가 설정되고,
        /// Critical 부위(Turret / Track)이면 OnDestroyed를 발생시킨다.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void TakeDamageServerRpc(float amount, TankPart targetPart = TankPart.None)
        {
            if (IsDestroyed || targetPart == TankPart.None) return;

            var state       = _partHP.Value;
            float newPartHP = Mathf.Max(0f, state.Get(targetPart) - amount);
            state.Set(targetPart, newPartHP);
            _partHP.Value = state;

            if (newPartHP <= 0f)
            {
                _breakdown.Value |= targetPart;

                if ((targetPart & CriticalParts) != TankPart.None)
                    OnDestroyed?.Invoke();
            }
        }

        /// <summary>
        /// 지정 부위를 수리한다. 부위 HP를 복원하고 Breakdown 플래그를 해제한다.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void RepairPartServerRpc(TankPart part)
        {
            if (part == TankPart.None) return;

            var state   = _partHP.Value;
            float newHP = Mathf.Min(_maxPartHP, state.Get(part) + _repairAmount);
            state.Set(part, newHP);
            _partHP.Value = state;

            // HP가 0 초과로 회복되면 Breakdown 해제
            if (newHP > 0f)
                _breakdown.Value &= ~part;
        }

#if UNITY_EDITOR
        /// <summary>
        /// 에디터 단독 테스트용 — NGO 없이 직접 데미지를 적용한다.
        /// EnemyProjectile 등 피격 코드에서 NGO 미실행 시 호출.
        /// </summary>
        public void ApplyDamageEditor(float amount, TankPart targetPart = TankPart.Turret)
        {
            // NetworkVariable을 직접 쓸 수 없으므로 이벤트만 발행
            var state = PartHPState.Full(_maxPartHP);
            float newHP = Mathf.Max(0f, state.Get(targetPart) - amount);
            state.Set(targetPart, newHP);
            OnPartHPChanged?.Invoke(state);
            Debug.Log($"[TankStatus][EDITOR] {name} {targetPart} 부위 {amount} 데미지 적용");
        }
#endif

        // ─── 내부 ─────────────────────────────────────────────────
        private void HandlePartHPChanged(PartHPState previous, PartHPState current)
            => OnPartHPChanged?.Invoke(current);
    }

    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 전차 부위 식별 플래그. 고장 여부 및 수리 대상 지정에 함께 사용한다.
    /// </summary>
    [Flags]
    public enum TankPart
    {
        None   = 0,
        Engine = 1 << 0,   // 엔진    — 이동 불가
        Turret = 1 << 1,   // 포탑    — Critical: 파손 시 게임 오버
        Barrel = 1 << 2,   // 포신    — 조준 불가
        Loader = 1 << 3,   // 장전기  — 장전 속도 저하
        Track  = 1 << 4,   // 궤도    — Critical: 파손 시 게임 오버
    }

    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 부위별 HP를 묶은 네트워크 직렬화 구조체.
    /// </summary>
    public struct PartHPState : INetworkSerializable, IEquatable<PartHPState>
    {
        public float Engine;
        public float Turret;
        public float Barrel;
        public float Loader;
        public float Track;

        public static PartHPState Full(float hp) =>
            new PartHPState { Engine = hp, Turret = hp, Barrel = hp, Loader = hp, Track = hp };

        public float Get(TankPart part) => part switch
        {
            TankPart.Engine => Engine,
            TankPart.Turret => Turret,
            TankPart.Barrel => Barrel,
            TankPart.Loader => Loader,
            TankPart.Track  => Track,
            _               => 0f
        };

        public void Set(TankPart part, float value)
        {
            switch (part)
            {
                case TankPart.Engine: Engine = value; break;
                case TankPart.Turret: Turret = value; break;
                case TankPart.Barrel: Barrel = value; break;
                case TankPart.Loader: Loader = value; break;
                case TankPart.Track:  Track  = value; break;
            }
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Engine);
            serializer.SerializeValue(ref Turret);
            serializer.SerializeValue(ref Barrel);
            serializer.SerializeValue(ref Loader);
            serializer.SerializeValue(ref Track);
        }

        public bool Equals(PartHPState other)
            => Engine == other.Engine && Turret == other.Turret &&
               Barrel == other.Barrel && Loader == other.Loader && Track == other.Track;
    }
}