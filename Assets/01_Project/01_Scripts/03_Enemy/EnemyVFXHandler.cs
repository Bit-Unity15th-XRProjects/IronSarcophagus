// ============================================================
// EnemyVFXHandler — 적 유닛 발사/착탄 VFX 처리 컴포넌트
//
// [에디터 셋업]
// 1. EnemyTank, EnemyInfantry 프리팹에 Add Component
// 2. Inspector 연결
//    ┌─ References ─────────────────────────────────────────┐
//    │  Enemy Base : 같은 오브젝트의 EnemyBase 서브클래스   │
//    └──────────────────────────────────────────────────────┘
//    ┌─ Muzzle VFX ─────────────────────────────────────────┐
//    │  Muzzle Flash VFX : 포구 파티클 프리팹               │
//    └──────────────────────────────────────────────────────┘
//    ┌─ Impact VFX Per Ammo Type ───────────────────────────┐
//    │  [0] APFSDS VFX : 관통 스파크 프리팹                 │
//    │  [1] HEAT VFX   : 메탈제트 폭발 프리팹               │
//    │  [2] HE VFX     : 대형 폭발 프리팹                   │
//    │  ※ AmmoType enum 순서와 동일: 0=APFSDS 1=HEAT 2=HE  │
//    │  ※ EnemyInfantry는 AmmoType 미지정 → [0] APFSDS 적용│
//    └──────────────────────────────────────────────────────┘
// ============================================================

using IronSarcophagus.Core;
using IronSarcophagus.Tank.Gunner;
using UnityEngine;

namespace IronSarcophagus.Enemy
{
    /// <summary>
    /// EnemyBase.OnFired / OnImpact를 구독하여
    /// 포구 파티클과 탄종별 착탄 VFX를 생성한다.
    /// EnemyTank, EnemyInfantry 프리팹에 부착한다.
    /// </summary>
    public class EnemyVFXHandler : MonoBehaviour
    {
        // ─── Inspector ───────────────────────────────────────────
        [Header("References")]
        [Tooltip("같은 오브젝트의 EnemyTank 또는 EnemyInfantry")]
        [SerializeField] private EnemyBase _enemyBase;

        [Header("Muzzle VFX")]
        [Tooltip("발사 시 포구 위치에 생성할 파티클 프리팹")]
        [SerializeField] private GameObject _muzzleFlashVFXPrefab;

        [Header("Impact VFX Per Ammo Type")]
        [Tooltip("AmmoType 순서와 동일 — [0]=APFSDS  [1]=HEAT  [2]=HE\n" +
                 "비워두면 해당 탄종 착탄 시 VFX 없음")]
        [SerializeField] private GameObject[] _impactVFXPrefabs = new GameObject[3];

        [Header("Options")]
        [Tooltip("true: BlastRadius > 0일 때 VFX 스케일을 반경에 비례하여 확대")]
        [SerializeField] private bool _scaleWithBlastRadius = true;
        [Tooltip("스케일 비례 계수 (VFX 설계 크기에 맞게 조정)")]
        [SerializeField] private float _blastScaleMultiplier = 1f;
        [Tooltip("착탄 지점에서 HitNormal 방향으로 스폰 위치를 올리는 거리(m). 권장: 0.1~0.3")]
        [SerializeField] private float _spawnNormalOffset = 0.15f;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void OnEnable()
        {
            if (_enemyBase != null)
            {
                _enemyBase.OnFired  += HandleFired;
                _enemyBase.OnImpact += HandleImpact;
            }
        }

        private void OnDisable()
        {
            if (_enemyBase != null)
            {
                _enemyBase.OnFired  -= HandleFired;
                _enemyBase.OnImpact -= HandleImpact;
            }
        }

        // ─── 이벤트 처리 ─────────────────────────────────────────

        private void HandleFired(Vector3 muzzlePos)
        {
            if (_muzzleFlashVFXPrefab == null) return;

            GameObject vfxObj = Instantiate(_muzzleFlashVFXPrefab, muzzlePos, Quaternion.identity);

            var ps = vfxObj.GetComponent<ParticleSystem>();
            if (ps != null)
            {
                var main = ps.main;
                if (main.stopAction != ParticleSystemStopAction.Destroy)
                    Destroy(vfxObj, main.duration + main.startLifetime.constantMax + 0.5f);
            }
            else
            {
                Destroy(vfxObj, 3f);
            }
        }

        private void HandleImpact(DamageInfo info)
        {
            VFXSpawnHelper.SpawnImpactVFX(info, _impactVFXPrefabs, _scaleWithBlastRadius, _blastScaleMultiplier, _spawnNormalOffset);
        }
    }
}
