using System;
using UnityEngine;
using IronSarcophagus.Tank;

namespace IronSarcophagus.Tank.Gunner
{
    /// <summary>
    /// 탄도 계산 담당.
    ///
    /// 의존 관계:
    ///   - LoadInteraction (LJY) → SetAmmoType() 호출 (장전 완료 시 탄종 전달)
    ///   - FireSystem             → GetImpactPoint(), CalculateTimeOfFlight() 사용
    ///   - GunnerHUD  (LJY)      → CalculateLaunchAngle(), SimulateTrajectory() 사용 (조준 보정 표시)
    /// </summary>
    public class BallisticCalc : MonoBehaviour
    {
        [Header("탄종 데이터")]
        [SerializeField] private AmmoData[] _ammoTypes;

        [Header("물리 레이어")]
        [SerializeField] private LayerMask _hitMask;        // 착탄 판정 레이어 (지형, 적)

        private AmmoData _currentAmmo;

        // ─── 공개 API ─────────────────────────────────────────────

        /// <summary>
        /// 장전된 탄종을 설정한다. LoadInteraction(LJY)이 장전 완료 시 호출.
        /// </summary>
        public void SetAmmoType(AmmoType type)
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// 목표 지점에 명중하기 위한 포신각을 반환한다.
        /// GunnerHUD의 조준 보정 마커 표시에 사용.
        /// </summary>
        /// <param name="muzzlePos">포구 월드 위치</param>
        /// <param name="targetPos">목표 월드 위치</param>
        /// <returns>필요한 피치 각도(도). 최대 사거리 초과 시 float.NaN</returns>
        public float CalculateLaunchAngle(Vector3 muzzlePos, Vector3 targetPos)
        {
            //지금은 비어있음
            throw new NotImplementedException();
        }

        /// <summary>
        /// 포구 위치·방향으로 발사했을 때의 착탄 지점을 반환한다.
        /// FireSystem이 피해 적용 대상을 결정할 때 사용.
        /// </summary>
        /// <returns>착탄 위치. _hitMask 내 오브젝트가 없으면 null</returns>
        public Vector3? GetImpactPoint(Vector3 muzzlePos, Vector3 muzzleDir)
        {
            //지금은 비어있음
            throw new NotImplementedException();
        }

        /// <summary>
        /// 포탄의 비행 시간(초)을 반환한다.
        /// FireSystem이 지연 피격 이펙트 타이밍을 맞출 때 사용.
        /// </summary>
        public float CalculateTimeOfFlight(Vector3 muzzlePos, Vector3 targetPos)
        {
            //지금은 비어있음
            throw new NotImplementedException();
        }

        /// <summary>
        /// 디버그 및 HUD 조준선 렌더용 궤도 샘플 배열을 반환한다.
        /// </summary>
        /// <param name="steps">샘플 포인트 수 (기본 30)</param>
        public Vector3[] SimulateTrajectory(Vector3 muzzlePos, Vector3 muzzleDir, int steps = 30)
        {
            throw new NotImplementedException();
        }

        /// <summary>현재 탄종의 데미지를 반환한다. FireSystem이 사용.</summary>
        public float GetCurrentDamage()
        {
            throw new NotImplementedException();
        }
    }
}

