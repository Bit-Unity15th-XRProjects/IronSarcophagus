// ============================================================
// ImpactVFXHandler — 착탄 VFX 처리 컴포넌트
//
// [에디터 셋업]
// 1. FireSystem이 붙은 GameObject (또는 Tank 루트)에 Add Component
// 2. Inspector 연결
//    ┌─ References ─────────────────────────────────────────┐
//    │  Fire System : FireSystem 컴포넌트                    │
//    └──────────────────────────────────────────────────────┘
//    ┌─ VFX Per Ammo Type ──────────────────────────────────┐
//    │  [0] APFSDS VFX : 관통 스파크 파티클 프리팹          │
//    │  [1] HEAT VFX   : 메탈제트 폭발 파티클 프리팹        │
//    │  [2] HE VFX     : 대형 폭발 파티클 프리팹            │
//    │  ※ AmmoType enum 순서와 동일: 0=APFSDS 1=HEAT 2=HE  │
//    └──────────────────────────────────────────────────────┘
//
// [동작]
//   FireSystem.OnImpact 구독 → 착탄 위치에 탄종에 맞는 VFX 프리팹 생성
//   BlastRadius > 0 (HE/HEAT)이면 VFX 스케일을 반경에 비례하여 조정
//   VFX 오브젝트는 ParticleSystem 재생 후 자동 삭제 (StopAction: Destroy 설정 권장)
// ============================================================

using IronSarcophagus.Core;
using UnityEngine;

namespace IronSarcophagus.Tank.Gunner
{
    /// <summary>
    /// FireSystem.OnImpact를 구독하여 착탄 위치에 탄종별 VFX를 생성한다.
    /// </summary>
    public class ImpactVFXHandler : MonoBehaviour
    {
        // ─── Inspector ───────────────────────────────────────────
        [Header("References")]
        [Tooltip("같은 오브젝트 또는 부모의 FireSystem")]
        [SerializeField] private FireSystem _fireSystem;

        [Header("VFX Per Ammo Type")]
        [Tooltip("AmmoType 순서와 동일 — [0]=APFSDS  [1]=HEAT  [2]=HE\n" +
                 "비워두면 해당 탄종 착탄 시 VFX 없음")]
        [SerializeField] private GameObject[] _impactVFXPrefabs = new GameObject[3];

        [Header("Options")]
        [Tooltip("true: BlastRadius > 0일 때 VFX 로컬 스케일을 반경에 비례하여 확대")]
        [SerializeField] private bool _scaleWithBlastRadius = true;
        [Tooltip("스케일 비례 계수 (VFX 설계 크기에 맞게 조정)")]
        [SerializeField] private float _blastScaleMultiplier = 1f;
        [Tooltip("착탄 지점에서 HitNormal 방향으로 스폰 위치를 올리는 거리(m).\n" +
                 "바닥 착탄 시 VFX가 지면에 묻히는 것을 방지. 권장: 0.1~0.3")]
        [SerializeField] private float _spawnNormalOffset = 0.15f;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void OnEnable()
        {
            if (_fireSystem != null)
                _fireSystem.OnImpact += HandleImpact;
        }

        private void OnDisable()
        {
            if (_fireSystem != null)
                _fireSystem.OnImpact -= HandleImpact;
        }

        // ─── 착탄 처리 ────────────────────────────────────────────

        private void HandleImpact(DamageInfo info)
        {
            VFXSpawnHelper.SpawnImpactVFX(info, _impactVFXPrefabs, _scaleWithBlastRadius, _blastScaleMultiplier, _spawnNormalOffset);
        }
    }

    /// <summary>
    /// 착탄 VFX 생성 로직 공유 헬퍼.
    /// ImpactVFXHandler(플레이어)와 EnemyVFXHandler(적) 양쪽에서 재사용한다.
    /// </summary>
    public static class VFXSpawnHelper
    {
        /// <summary>
        /// info.HitPoint 위치에 AmmoType에 맞는 VFX 프리팹을 생성한다.
        /// </summary>
        public static void SpawnImpactVFX(
            DamageInfo info,
            GameObject[] prefabs,
            bool scaleWithBlastRadius,
            float blastScaleMultiplier,
            float spawnNormalOffset = 0f)
        {
            int idx = (int)info.AmmoType;
            if (idx < 0 || idx >= prefabs.Length) return;

            GameObject prefab = prefabs[idx];
            if (prefab == null) return;

            Quaternion rot = info.HitNormal.sqrMagnitude > 0f
                ? Quaternion.LookRotation(info.HitNormal)
                : Quaternion.identity;

            // HitNormal 방향으로 살짝 띄워 VFX가 지면/표면에 묻히지 않도록
            Vector3 spawnPos = info.HitPoint + info.HitNormal.normalized * spawnNormalOffset;
            GameObject vfxObj = UnityEngine.Object.Instantiate(prefab, spawnPos, rot);

            if (scaleWithBlastRadius && info.BlastRadius > 0f)
                vfxObj.transform.localScale = Vector3.one * (info.BlastRadius * blastScaleMultiplier);

            var ps = vfxObj.GetComponent<ParticleSystem>();
            if (ps != null)
            {
                var main = ps.main;
                if (main.stopAction != ParticleSystemStopAction.Destroy)
                    UnityEngine.Object.Destroy(vfxObj, main.duration + main.startLifetime.constantMax + 0.5f);
            }
            else
            {
                UnityEngine.Object.Destroy(vfxObj, 5f);
            }
        }
    }
}
