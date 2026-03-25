using System;
using IronSarcophagus.Core;
using IronSarcophagus.Tank;
using UnityEngine;

namespace IronSarcophagus.Tank.Gunner
{
    /// <summary>
    /// 탄도 계산 담당.
    ///
    /// 의존 관계:
    ///   - BarrelLoader (LJY) → SetAmmoData() 호출 (장전 완료 시 탄종 전달)
    ///   - FireSystem         → GetImpactPoint(), CalculateTimeOfFlight() 사용
    /// </summary>
    public class BallisticCalc : MonoBehaviour
    {
        [Header("물리 레이어")]
        [SerializeField] private LayerMask _hitMask;        // 착탄 판정 레이어 (지형, 적)

        private AmmoData _currentAmmo;

        // ─── 공개 API ─────────────────────────────────────────────

        /// <summary>
        /// 장전된 탄종 데이터를 설정한다. BarrelLoader가 장전 완료 시 호출.
        /// </summary>
        public void SetAmmoData(AmmoData data)
        {
            _currentAmmo = data;
        }

        /// <summary>
        /// 포구 위치·방향으로 발사했을 때의 착탄 지점을 반환한다.
        /// SimulateTrajectory()와 동일한 포물선 경로를 사용하므로
        /// 시각 발사체의 탄착점과 피해 판정 위치가 일치한다.
        /// </summary>
        /// <returns>착탄 위치. 탄종 미설정 또는 충돌 없으면 null</returns>
        public Vector3? GetImpactPoint(Vector3 muzzlePos, Vector3 muzzleDir)
        {
            if (_currentAmmo == null) return null;

            Vector3[] points = SimulateTrajectory(muzzlePos, muzzleDir);
            if (points.Length == 0) return null;
            return points[^1];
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

            const float dt = GameConst.Ballistic.FlightTimeStep;
            const int maxSteps = GameConst.Ballistic.FlightMaxSteps;
            Vector3 pos = muzzlePos;
            Vector3 vel = (targetPos - muzzlePos).normalized * _currentAmmo.MuzzleVelocity;
            float closestDist = float.MaxValue;
            float time = 0f;

            for (int i = 0; i < maxSteps; i++)
            {
                vel += Vector3.down * GameConst.Physics.Gravity * dt;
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
        /// 포물선 탄도를 시뮬레이션한 포인트 배열을 반환한다.
        /// - GetImpactPoint()의 착탄 판정 경로로 사용
        /// - HUD 조준선 렌더 및 디버그용으로도 사용
        /// 충돌이 발생하면 그 직전 지점에서 배열을 잘라서 반환한다.
        /// </summary>
        /// <param name="steps">샘플 포인트 수 (기본 50)</param>
        public Vector3[] SimulateTrajectory(Vector3 muzzlePos, Vector3 muzzleDir, int steps = 50)
        {
            if (_currentAmmo == null) return Array.Empty<Vector3>();

            Vector3[] points = new Vector3[steps];
            Vector3 pos = muzzlePos;
            Vector3 vel = muzzleDir * _currentAmmo.MuzzleVelocity;
            float dt = GameConst.Ballistic.TrajectoryTimeStep;

            for(int i = 0; i < steps; i++)
            {
                points[i] = pos;

                Vector3 nextPos = pos + vel * dt;
                vel += Vector3.down * GameConst.Physics.Gravity * dt;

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

        /// <summary>현재 탄종의 포구 속도(m/s)를 반환한다. 시각 발사체 속도 설정에 사용.</summary>
        public float GetCurrentMuzzleVelocity()
        {
            return _currentAmmo?.MuzzleVelocity ?? GameConst.Ballistic.DefaultMuzzleVelocity;
        }

        /// <summary>현재 탄종의 관통력(mm)을 반환한다. DamageInfo 생성에 사용.</summary>
        public float GetCurrentPenetrationMm() => _currentAmmo?.PenetrationMm ?? 0f;

        /// <summary>현재 탄종의 폭발 반경(m)을 반환한다. DamageInfo 생성에 사용.</summary>
        public float GetCurrentBlastRadius() => _currentAmmo?.BlastRadius ?? 0f;

        /// <summary>현재 탄종 열거형을 반환한다. DamageInfo 생성에 사용.</summary>
        public AmmoType GetCurrentAmmoType() => _currentAmmo?.Type ?? AmmoType.APFSDS;

        /// <summary>
        /// 포물선 탄도를 시뮬레이션하여 착탄 지점과 피격면 법선을 반환한다.
        /// FireSystem이 DamageInfo를 구성할 때 사용한다.
        /// SimulateTrajectory()와 동일한 경로를 사용하므로 시각 발사체 탄착점과 일치한다.
        /// </summary>
        /// <param name="muzzlePos">포구 위치</param>
        /// <param name="muzzleDir">포구 방향 (normalized)</param>
        /// <param name="impactPoint">착탄 세계 좌표 (실패 시 zero)</param>
        /// <param name="hitNormal">피격면 법선 (실패 시 Vector3.up)</param>
        /// <returns>착탄 성공 여부</returns>
        public bool TryGetImpactData(Vector3 muzzlePos, Vector3 muzzleDir,
            out Vector3 impactPoint, out Vector3 hitNormal)
        {
            impactPoint = Vector3.zero;
            hitNormal   = Vector3.up;

#if UNITY_EDITOR
            if (_currentAmmo == null)
            {
                UnityEngine.Debug.Log("[BallisticCalc] _currentAmmo == null — BarrelLoader.SetAmmoData() 미호출 또는 탄 미장전");
                return false;
            }
#else
            if (_currentAmmo == null) return false;
#endif

            const int maxSteps = 50;
            float     dt       = GameConst.Ballistic.TrajectoryTimeStep;
            Vector3   pos      = muzzlePos;
            Vector3   vel      = muzzleDir * _currentAmmo.MuzzleVelocity;
            Vector3   prevPos  = pos;

            for (int i = 0; i < maxSteps; i++)
            {
                Vector3 nextPos = pos + vel * dt;
                vel += Vector3.down * GameConst.Physics.Gravity * dt;

                if (i > 0 && Physics.Linecast(prevPos, nextPos, out RaycastHit hit, _hitMask))
                {
                    impactPoint = hit.point;
                    hitNormal   = hit.normal;
                    return true;
                }

                prevPos = pos;
                pos     = nextPos;
            }

#if UNITY_EDITOR
            UnityEngine.Debug.Log($"[BallisticCalc] {maxSteps}스텝 ({maxSteps * dt:F1}초) 내 착탄 없음 — 탄속: {_currentAmmo.MuzzleVelocity} m/s / 포구방향: {muzzleDir}");
#endif
            return false;
        }
    }
}

