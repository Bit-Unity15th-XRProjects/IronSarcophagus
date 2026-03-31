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
    /// 부위별 특성:
    ///   - Hull     : 최고 내구도. 전방/측면/후방 방향별 장갑. HP 0 → 전차 파괴 (Critical)
    ///   - Turret   : 전방/측면/후방 방향별 장갑. HP 0 → 조준 불가. Hull·Barrel에 전이 데미지
    ///   - AmmoRack : 탄약고. HP 0 → 유폭으로 전차 파괴 (Critical). 파손 시 장전 불가
    ///   - Engine : 기능 상실 (이동 불가). 게임 오버 아님
    ///   - Barrel : 기능 상실 (조준 불가). 게임 오버 아님
    ///   - Track  : 기능 상실 (이동 불가). 게임 오버 아님
    ///
    /// 피격 흐름 (Hull / Turret):
    ///   1. ArmorProfile.GetThickness(hitNormal, tankForward) → 면 방향별 장갑 두께 결정
    ///   2. DamageInfo.EffectivePenetrationMm (cos 감쇠) >= 장갑 두께 → 관통 → BaseDamage 적용
    ///   3. 관통 실패 → BaseDamage * GameConst.Tank.RicochetDamageMult (충격파만)
    ///
    /// 피격 흐름 (기타 부위):
    ///   cos(angle) 배율만 적용하여 BaseDamage 차감.
    /// </summary>
    public class TankStatus : NetworkBehaviour, IDamageable
    {
        // ─── Critical 부위 정의 ───────────────────────────────────
        private const TankPart CriticalParts = TankPart.Hull | TankPart.AmmoRack;

        // ─── 설정값 ──────────────────────────────────────────────
        [Header("Part HP")]
        [Tooltip("엔진/포탑/포신/장전기/궤도의 최대 HP")]
        [SerializeField] private float _maxPartHP  = 50f;
        [Tooltip("차체(Hull) 최대 HP. 다른 부위보다 높게 설정 권장.")]
        [SerializeField] private float _maxHullHP  = 120f;
        [SerializeField] private float _repairAmount = 5f;

        [Header("Hull 장갑 (mm)")]
        [SerializeField] private ArmorProfile _hullArmor   = new ArmorProfile { FrontMm = 120f, SideMm = 60f, RearMm = 40f };

        [Header("Turret 장갑 (mm)")]
        [SerializeField] private ArmorProfile _turretArmor = new ArmorProfile { FrontMm = 100f, SideMm = 60f, RearMm = 40f };

        [Header("부위 파괴 데미지 전이")]
        [Tooltip("Track 파괴 시 Hull 전이 배율 (0~1)")]
        [SerializeField, Range(0f, 1f)] private float _trackToHullMult   = 0.2f;
        [Tooltip("Barrel 파괴 시 Turret 전이 배율 (0~1)")]
        [SerializeField, Range(0f, 1f)] private float _barrelToTurretMult = 0.5f;
        [Tooltip("Turret 파괴 시 Hull 전이 배율 (0~1)")]
        [SerializeField, Range(0f, 1f)] private float _turretToHullMult  = 0.3f;
        [Tooltip("Turret 파괴 시 Barrel 전이 배율 (0~1)")]
        [SerializeField, Range(0f, 1f)] private float _turretToBarrelMult = 0.4f;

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
        public event Action<PartHPState> OnPartHPChanged;
        public event Action OnDestroyed;
        /// <summary>피격 시 모든 클라이언트에서 발화. part = 피격 부위, hitNormal = 월드 공간 피격면 법선.</summary>
        public event Action<TankPart, Vector3> OnPartDamaged;

        // ─── 프로퍼티 ─────────────────────────────────────────────
        public float       MaxPartHP  => _maxPartHP;
        public float       MaxHullHP  => _maxHullHP;
        public TankPart    Breakdown  => _breakdown.Value;
        public PartHPState PartHP     => _partHP.Value;
        public bool IsDestroyed => (_breakdown.Value & CriticalParts) != TankPart.None;

        // ─── 생애주기 ─────────────────────────────────────────────
        public override void OnNetworkSpawn()
        {
            if (IsServer)
                _partHP.Value = PartHPState.Full(
                    _maxPartHP - GameConst.Tank.InitialHPPenalty,
                    _maxHullHP - GameConst.Tank.InitialHPPenalty);

            _partHP.OnValueChanged += HandlePartHPChanged;
            OnPartHPChanged?.Invoke(_partHP.Value);
        }

        public override void OnNetworkDespawn()
        {
            _partHP.OnValueChanged -= HandlePartHPChanged;
        }

        // ─── IDamageable 구현 ─────────────────────────────────────

        /// <summary>
        /// Hull / Turret : 방향별 장갑 두께 + 관통 판정 후 데미지 결정.
        /// 기타 부위     : cos(angle) 배율 적용 후 데미지 결정.
        /// 계산 완료 후 TakeDamageServerRpc 호출.
        /// </summary>
        public void TakeDamage(DamageInfo info)
        {
            TankPart part = info.HitPart != TankPart.None ? info.HitPart : TankPart.Turret;

            float finalDamage = CalculateFinalDamage(info, part);

            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                TakeDamageServerRpc(finalDamage, part, info.HitNormal);
#if UNITY_EDITOR
            else
                ApplyDamageEditor(finalDamage, part);
#endif
        }

        // ─── 공개 API ─────────────────────────────────────────────

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void TakeDamageServerRpc(float amount, TankPart targetPart = TankPart.None, Vector3 hitNormal = default)
        {
            if (IsDestroyed || targetPart == TankPart.None) return;

            var state       = _partHP.Value;
            float newPartHP = Mathf.Max(0f, state.Get(targetPart) - amount);
            state.Set(targetPart, newPartHP);
            _partHP.Value = state;

            NotifyHitClientRpc(targetPart, hitNormal);

            if (newPartHP <= 0f)
            {
                _breakdown.Value |= targetPart;

                if ((targetPart & CriticalParts) != TankPart.None)
                    OnDestroyed?.Invoke();
                else
                    ApplySpilloverDamage(targetPart, amount, state);
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void NotifyHitClientRpc(TankPart part, Vector3 hitNormal)
            => OnPartDamaged?.Invoke(part, hitNormal);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void RepairPartServerRpc(TankPart part)
        {
            if (part == TankPart.None) return;

            float maxHP = part == TankPart.Hull ? _maxHullHP : _maxPartHP;
            var state   = _partHP.Value;
            float newHP = Mathf.Min(maxHP, state.Get(part) + _repairAmount);
            state.Set(part, newHP);
            _partHP.Value = state;

            if (newHP > 0f)
                _breakdown.Value &= ~part;
        }

#if UNITY_EDITOR
        public void ApplyDamageEditor(float amount, TankPart targetPart = TankPart.Turret)
        {
            var state = PartHPState.Full(_maxPartHP, _maxHullHP);
            float newHP = Mathf.Max(0f, state.Get(targetPart) - amount);
            state.Set(targetPart, newHP);
            OnPartHPChanged?.Invoke(state);
            UnityEngine.Debug.Log($"[TankStatus][EDITOR] {name} {targetPart} 부위 {amount} 데미지 적용");
        }
#endif

        // ─── 내부 ─────────────────────────────────────────────────

        /// <summary>
        /// 부위별 최종 데미지를 계산한다.
        /// Hull / Turret : 방향별 장갑 + 관통 판정
        /// 기타 부위     : cos(angle) 배율만 적용
        /// </summary>
        private float CalculateFinalDamage(DamageInfo info, TankPart part)
        {
            if (part == TankPart.Hull || part == TankPart.Turret)
            {
                ArmorProfile armor = part == TankPart.Hull ? _hullArmor : _turretArmor;
                float thickness    = armor.GetThickness(info.HitNormal, transform.forward);

                bool penetrated = info.PenetrationMm <= 0f ||
                                  info.EffectivePenetrationMm >= thickness;

                return penetrated
                    ? info.BaseDamage
                    : info.BaseDamage * GameConst.Tank.RicochetDamageMult;
            }

            // 기타 부위: 각도 감쇠만 적용
            float cosAngle = info.ProjectileDir.sqrMagnitude > 0f
                ? Mathf.Clamp01(Vector3.Dot(-info.ProjectileDir, info.HitNormal))
                : 1f;
            return info.BaseDamage * cosAngle;
        }

        /// <summary>
        /// 부위 파괴 시 인접 부위에 전이 데미지를 적용한다 (서버 전용).
        /// Track  → Hull
        /// Barrel → Turret
        /// Turret → Hull, Barrel
        /// </summary>
        private void ApplySpilloverDamage(TankPart destroyedPart, float originalDamage, PartHPState state)
        {
            switch (destroyedPart)
            {
                case TankPart.Track:
                    ApplySpillover(ref state, TankPart.Hull,   originalDamage * _trackToHullMult);
                    break;
                case TankPart.Barrel:
                    ApplySpillover(ref state, TankPart.Turret, originalDamage * _barrelToTurretMult);
                    break;
                case TankPart.Turret:
                    ApplySpillover(ref state, TankPart.Hull,   originalDamage * _turretToHullMult);
                    ApplySpillover(ref state, TankPart.Barrel, originalDamage * _turretToBarrelMult);
                    break;
            }
            _partHP.Value = state;
        }

        private void ApplySpillover(ref PartHPState state, TankPart target, float damage)
        {
            float newHP = Mathf.Max(0f, state.Get(target) - damage);
            state.Set(target, newHP);

            if (newHP <= 0f)
            {
                _breakdown.Value |= target;
                if ((target & CriticalParts) != TankPart.None)
                    OnDestroyed?.Invoke();
            }
        }

        private void HandlePartHPChanged(PartHPState previous, PartHPState current)
            => OnPartHPChanged?.Invoke(current);
    }

    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Hull / Turret의 방향별 장갑 두께 프로파일.
    /// 전방 &gt; 측면 &gt; 후방 순으로 두껍게 설정하는 것을 권장한다.
    ///
    /// 전방/후방 판정 기준:
    ///   dot(hitNormal, tankForward) > threshold  → 전방 피격
    ///   dot(hitNormal, tankForward) &lt; -threshold → 후방 피격
    ///   그 외                                    → 측면 피격
    /// </summary>
    [Serializable]
    public struct ArmorProfile
    {
        [Tooltip("전방 장갑 두께 (mm)")]
        public float FrontMm;
        [Tooltip("측면 장갑 두께 (mm)")]
        public float SideMm;
        [Tooltip("후방 장갑 두께 (mm)")]
        public float RearMm;

        /// <summary>기본 Hull 장갑 프리셋. 전방 120 / 측면 60 / 후방 40.</summary>
        public static ArmorProfile DefaultHull   => new ArmorProfile { FrontMm = 120f, SideMm = 60f, RearMm = 40f };
        /// <summary>기본 Turret 장갑 프리셋. 전방 100 / 측면 60 / 후방 40.</summary>
        public static ArmorProfile DefaultTurret => new ArmorProfile { FrontMm = 100f, SideMm = 60f, RearMm = 40f };

        /// <summary>
        /// hitNormal과 tankForward의 dot product로 피격 면을 결정하고 해당 두께를 반환한다.
        /// dot &gt; threshold  → 전방 (전방 장갑)
        /// dot &lt; -threshold → 후방 (후방 장갑)
        /// 그 외            → 측면 (측면 장갑)
        /// </summary>
        public float GetThickness(Vector3 hitNormal, Vector3 tankForward)
        {
            float dot = Vector3.Dot(hitNormal, tankForward);
            if (dot >  GameConst.Tank.ArmorFaceDotThreshold) return FrontMm;
            if (dot < -GameConst.Tank.ArmorFaceDotThreshold) return RearMm;
            return SideMm;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 부위별 HP를 묶은 네트워크 직렬화 구조체.
    /// TankPart 열거형은 Core.TankPart에 정의됨.
    /// </summary>
    public struct PartHPState : INetworkSerializable, IEquatable<PartHPState>
    {
        public float Engine;
        public float Turret;
        public float Barrel;
        public float AmmoRack;
        public float Track;
        public float Hull;

        /// <summary>모든 부위를 지정 HP로 초기화한다. Hull은 별도 HP를 사용한다.</summary>
        public static PartHPState Full(float partHp, float hullHp) =>
            new PartHPState
            {
                Engine = partHp, Turret = partHp, Barrel = partHp,
                AmmoRack = partHp, Track  = partHp, Hull   = hullHp,
            };

        public float Get(TankPart part) => part switch
        {
            TankPart.Engine => Engine,
            TankPart.Turret => Turret,
            TankPart.Barrel => Barrel,
            TankPart.AmmoRack => AmmoRack,
            TankPart.Track  => Track,
            TankPart.Hull   => Hull,
            _               => 0f
        };

        public void Set(TankPart part, float value)
        {
            switch (part)
            {
                case TankPart.Engine: Engine = value; break;
                case TankPart.Turret: Turret = value; break;
                case TankPart.Barrel: Barrel = value; break;
                case TankPart.AmmoRack: AmmoRack = value; break;
                case TankPart.Track:  Track  = value; break;
                case TankPart.Hull:   Hull   = value; break;
            }
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Engine);
            serializer.SerializeValue(ref Turret);
            serializer.SerializeValue(ref Barrel);
            serializer.SerializeValue(ref AmmoRack);
            serializer.SerializeValue(ref Track);
            serializer.SerializeValue(ref Hull);
        }

        public bool Equals(PartHPState other)
            => Engine == other.Engine && Turret == other.Turret &&
               Barrel == other.Barrel && AmmoRack == other.AmmoRack &&
               Track  == other.Track  && Hull   == other.Hull;
    }
}
