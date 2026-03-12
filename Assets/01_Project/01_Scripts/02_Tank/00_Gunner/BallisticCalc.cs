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
            _currentAmmo = System.Array.Find(_ammoTypes, a => a.Type == type);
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
            if(Physics.Raycast(muzzlePos, muzzleDir, out RaycastHit hit, 2000f, _hitMask))
                return hit.point;

            else
                return null;
        }

        /// <summary>
        /// 포탄의 비행 시간(초)을 반환한다.
        /// FireSystem이 지연 피격 이펙트 타이밍을 맞출 때 사용.
        /// 모든 탄종 공통으로 포물선 시뮬레이션을 사용한다.
        /// (탄속 차이가 자연스럽게 곡률 차이로 표현됨)
        /// </summary>
        public float CalculateTimeOfFlight(Vector3 muzzlePos, Vector3 targetPos)
        {
            if (_currentAmmo == null) return 0f;

            const float dt = 0.02f;
            const int maxSteps = 500;
            Vector3 pos = muzzlePos;
            Vector3 vel = (targetPos - muzzlePos).normalized * _currentAmmo.MuzzleVelocity;
            float closestDist = float.MaxValue;
            float time = 0f;

            for (int i = 0; i < maxSteps; i++)
            {
                vel += Vector3.down * 9.81f * dt;
                pos += vel * dt;
                time += dt;

                float dist = Vector3.Distance(pos, targetPos);
                if (dist < closestDist)
                    closestDist = dist;
                else
                    break; // 목표에서 멀어지기 시작하면 종료
            }

            return time;
        }

        /// <summary>
        /// 디버그 및 HUD 조준선 렌더용 궤도 샘플 배열을 반환한다.
        /// </summary>
        /// <param name="steps">샘플 포인트 수 (기본 30)</param>
        public Vector3[] SimulateTrajectory(Vector3 muzzlePos, Vector3 muzzleDir, int steps = 30)
        {
            Vector3[] points = new Vector3[steps];
            Vector3 pos = muzzlePos;
            Vector3 vel = muzzleDir * _currentAmmo.MuzzleVelocity;
            float dt = 0.05f;

            for(int i = 0; i < steps; i++)
            {
                points[i] = pos;

                Vector3 nextPos = pos + vel * dt;
                vel += Vector3.down * 9.81f * dt;

                if(i > 0 && Physics.Linecast(points[i - 1], nextPos, _hitMask)){
                    //0 ~ i
                    return points[..( i + 1)];
                }
                pos = nextPos;
            }
            return points;
        }

        /// <summary>현재 탄종의 데미지를 반환한다. FireSystem이 사용.</summary>
        public float GetCurrentDamage()
        {
            // AmmoData가 설정되지 않았으면 0 반환
            return _currentAmmo?.Damage ?? 0f;
        }
    }
}

