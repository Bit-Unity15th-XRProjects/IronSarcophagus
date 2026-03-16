using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 전차의 HP 및 부위별 고장 상태를 관리한다.
    /// NetworkBehaviour로 서버 권한으로 동기화된다.
    ///
    /// 의존 관계:
    ///   - FireSystem (Gunner) → TakeDamage() 호출 (적 전차에게 피해)
    ///   - RepairInteraction (LJY) → Repair() 호출
    ///   - GunnerHUD, EnemyAI → OnHPChanged 구독
    /// </summary>
    public class TankStatus : NetworkBehaviour
    {
        // ─── 설정값 ──────────────────────────────────────────────
        [Header("HP")]
        [SerializeField] private float _maxHP = 100f;

        // ─── 네트워크 변수 ────────────────────────────────────────
        private NetworkVariable<float> _currentHP =
            new NetworkVariable<float>(
                100f,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private NetworkVariable<BreakdownFlags> _breakdownFlags =
            new NetworkVariable<BreakdownFlags>(
                BreakdownFlags.None,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        // ─── 이벤트 ──────────────────────────────────────────────
        /// <summary>매개변수: (currentHP, maxHP)</summary>
        public event Action<float, float> OnHPChanged;

        public event Action OnDestroyed;

        // ─── 프로퍼티 ─────────────────────────────────────────────
        public float CurrentHP => _currentHP.Value;
        public float MaxHP => _maxHP;
        public BreakdownFlags Breakdown => _breakdownFlags.Value;

        public bool IsDestroyed => _currentHP.Value <= 0f;

        // ─── 생애주기 ─────────────────────────────────────────────
        public override void OnNetworkSpawn()
        {
            _currentHP.OnValueChanged += HandleHPChanged;
        }

        public override void OnNetworkDespawn()
        {
            _currentHP.OnValueChanged -= HandleHPChanged;
        }

        // ─── 공개 API ─────────────────────────────────────────────

        /// <summary>
        /// 데미지를 적용한다. 서버에서만 호출한다.
        /// 부위 고장이 발생할 경우 BreakdownFlags에 추가된다.
        /// </summary>
        [Rpc(SendTo.Server)]
        public void TakeDamageServerRpc(float amount, BreakdownFlags causeBreakdown = BreakdownFlags.None)
        {
            if (IsDestroyed) return;

            _currentHP.Value = Mathf.Max(0f, _currentHP.Value - amount);

            if (causeBreakdown != BreakdownFlags.None)
                _breakdownFlags.Value |= causeBreakdown;

            if (_currentHP.Value <= 0f)
                OnDestroyed?.Invoke();
        }

        /// <summary>
        /// HP를 회복한다. 부위 고장도 동시에 해제 가능하다.
        /// 서버에서만 호출한다.
        /// </summary>
        [Rpc(SendTo.Server)]
        public void RepairServerRpc(float amount, BreakdownFlags fixBreakdown = BreakdownFlags.None)
        {
            _currentHP.Value = Mathf.Min(_maxHP, _currentHP.Value + amount);

            if (fixBreakdown != BreakdownFlags.None)
                _breakdownFlags.Value &= ~fixBreakdown;
        }

#if UNITY_EDITOR
        /// <summary>
        /// 에디터 단독 테스트용 — NGO 없이 직접 데미지를 적용한다.
        /// EnemyProjectile 등 피격 코드에서 NGO 미실행 시 호출.
        /// </summary>
        public void ApplyDamageEditor(float amount)
        {
            // NetworkVariable을 직접 쓸 수 없으므로 이벤트만 발행
            OnHPChanged?.Invoke(Mathf.Max(0f, _maxHP - amount), _maxHP);
            Debug.Log($"[TankStatus][EDITOR] {name} 피격 {amount} 데미지");
        }
#endif
        // ─── 내부 ─────────────────────────────────────────────────
        private void HandleHPChanged(float previous, float current)
        {
            OnHPChanged?.Invoke(current, _maxHP);
        }
        
    }

    /// <summary>
    /// 전차의 부위별 고장 상태 플래그.
    /// 복수 부위가 동시에 고장날 수 있도록 [Flags]로 정의한다.
    /// </summary>
    [Flags]
    public enum BreakdownFlags
    {
        None        = 0,
        Engine      = 1 << 0,   // 엔진 — 이동 불가
        Turret      = 1 << 1,   // 포탑 선회 불가
        Barrel      = 1 << 2,   // 포신 조준 불가
        Loader      = 1 << 3,   // 장전 속도 저하
        Track       = 1 << 4,   // 궤도 파손 — 선회 불가
    }
}