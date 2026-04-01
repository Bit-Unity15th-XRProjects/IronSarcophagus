// ============================================================
// EnemySoundController — 적 로컬 사운드 컨트롤러
//
// [에디터 셋업]
//   1. 적 프리팹 루트에 Add Component
//   2. Inspector 연결
//      ┌─ References ────────────────────────────────────────┐
//      │  Enemy : EnemyBase 컴포넌트 (GetComponent 자동)     │
//      └─────────────────────────────────────────────────────┘
//      ┌─ Sound Data ────────────────────────────────────────┐
//      │  Fire Sound   : 적 발사음 SoundData                 │
//      │  Impact Sound : 착탄 폭발음 SoundData               │
//      │  Death Sound  : 적 사망음 SoundData                 │
//      └─────────────────────────────────────────────────────┘
//
// [동작]
//   - EnemyBase.OnFired  구독 → 포구 위치에 발사음
//   - EnemyBase.OnImpact 구독 → 착탄 위치에 폭발음
//   - EnemyBase.OnDied   구독 → 적 위치에 사망음
//
//   NetworkBehaviour 불필요 — 이벤트 구독만으로 처리
// ============================================================

using IronSarcophagus.Core;
using IronSarcophagus.Enemy;
using UnityEngine;

namespace IronSarcophagus.Sound
{
    public class EnemySoundController : MonoBehaviour
    {
        // ─── Inspector ───────────────────────────────────────────
        [Header("Sound Data")]
        [SerializeField] private SoundData _fireSound;
        [SerializeField] private SoundData _impactSound;
        [SerializeField] private SoundData _deathSound;

        // ─── 런타임 ──────────────────────────────────────────────
        private EnemyBase _enemy;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void Awake()
        {
            _enemy = GetComponent<EnemyBase>();
            if (_enemy == null)
                Debug.LogWarning("[EnemySoundController] EnemyBase를 찾을 수 없습니다.", this);
        }

        private void OnEnable()
        {
            if (_enemy == null) return;
            _enemy.OnFired  += HandleFired;
            _enemy.OnImpact += HandleImpact;
            _enemy.OnDied   += HandleDied;
        }

        private void OnDisable()
        {
            if (_enemy == null) return;
            _enemy.OnFired  -= HandleFired;
            _enemy.OnImpact -= HandleImpact;
            _enemy.OnDied   -= HandleDied;
        }

        // ─── 핸들러 ──────────────────────────────────────────────

        private void HandleFired(Vector3 muzzlePos)
        {
            if (SoundManager.Instance == null || _fireSound == null) return;
            SoundManager.Instance.PlayAt(_fireSound, muzzlePos);
        }

        private void HandleImpact(DamageInfo info)
        {
            if (SoundManager.Instance == null || _impactSound == null) return;
            SoundManager.Instance.PlayAt(_impactSound, info.HitPoint);
        }

        private void HandleDied()
        {
            if (SoundManager.Instance == null || _deathSound == null) return;
            SoundManager.Instance.PlayAt(_deathSound, transform.position);
        }
    }
}
