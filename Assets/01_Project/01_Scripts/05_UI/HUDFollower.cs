// ============================================================
// HUDFollower — World Space HUD 카메라 추적 컴포넌트
//
// [셋업]
// 1. SharedHUD / DriverHUD Canvas 루트에 이 컴포넌트를 추가한다.
//    Canvas Render Mode : World Space
//
// 2. LocalHUDManager.Attach() 호출 시 _cameraTf가 자동으로 설정된다.
//    직접 설정하려면 SetCamera(Transform) 호출.
//
// [동작]
//   매 프레임(LateUpdate) 카메라 정면 (_followDistance)m 앞, (_heightOffset)m 높이에
//   목표 위치를 계산한다.
//   Instant Follow = false : Lerp/Slerp로 부드럽게 추적 (SharedHUD 권장)
//   Instant Follow = true  : 보간 없이 즉시 배치 (DriverHUD 권장 — 차체 이동 시 밀림 방지)
//   상하(Pitch) 추적 없음 — 수평(Yaw)만 따름
//
// [Inspector 설정 권장값]
//   Follow Distance : 0.6  (눈에서 60cm 앞)
//   Height Offset   : -0.1 (시선 중앙보다 10cm 아래)
//   Follow Speed    : 4.0  (Instant = false 일 때만 사용)
//   Rotate Speed    : 6.0  (Instant = false 일 때만 사용)
// ============================================================

using UnityEngine;

namespace IronSarcophagus.UI
{
    /// <summary>
    /// World Space Canvas를 지정한 카메라 앞에서 LateUpdate에서 추적한다.
    /// Instant Follow 체크 시 보간 없이 즉시 배치 (DriverHUD용).
    /// LocalHUDManager.Attach() 시 SetCamera()로 카메라 Transform을 전달받는다.
    /// </summary>
    public class HUDFollower : MonoBehaviour
    {
        [Header("추적 설정")]
        [Tooltip("카메라 정면 기준 HUD 거리 (m)")]
        [SerializeField] private float _followDistance = 0.6f;

        [Tooltip("시선 중앙 기준 수직 오프셋 (m). 음수 = 아래")]
        [SerializeField] private float _heightOffset = -0.1f;

        [Tooltip("true = 보간 없이 즉시 배치 (DriverHUD) / false = Lerp 부드럽게 추적 (SharedHUD)")]
        [SerializeField] private bool _instantFollow = false;

        [Tooltip("위치 추적 속도 (Instant = false 일 때만 적용)")]
        [SerializeField] private float _followSpeed = 4f;

        [Tooltip("회전 추적 속도 (Instant = false 일 때만 적용)")]
        [SerializeField] private float _rotateSpeed = 6f;

        // ─── 내부 ─────────────────────────────────────────────────
        private Transform _cameraTf;

        // ─── 공개 API ─────────────────────────────────────────────

        /// <summary>추적 기준 카메라를 설정한다. LocalHUDManager에서 호출.</summary>
        public void SetCamera(Transform cameraTf)
        {
            _cameraTf = cameraTf;

            if (_cameraTf == null) return;

            // 초기 위치를 즉시 카메라 정면으로 배치 (_cameraTf null 체크 통과 후 호출)
            Vector3 initPos = CalcTargetPosition();
            if (initPos != Vector3.zero)
            {
                transform.position = initPos;
                transform.rotation = CalcTargetRotation();
            }
        }

        // ─── 생애주기 ─────────────────────────────────────────────
        private void LateUpdate()
        {
            if (_cameraTf == null) return;

            if (_instantFollow)
            {
                transform.position = CalcTargetPosition();
                transform.rotation = CalcTargetRotation();
            }
            else
            {
                transform.position = Vector3.Lerp(
                    transform.position,
                    CalcTargetPosition(),
                    Time.deltaTime * _followSpeed);

                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    CalcTargetRotation(),
                    Time.deltaTime * _rotateSpeed);
            }
        }

        // ─── 내부 계산 ────────────────────────────────────────────

        /// <summary>카메라 수평 정면(Yaw만, 피치 제외) 기준 목표 위치를 반환한다.</summary>
        private Vector3 CalcTargetPosition()
        {
            Vector3 forward = _cameraTf.forward;
            forward.y = 0f;                          // 상하 추적 제외 — 수평 방향만 사용
            if (forward.sqrMagnitude < 0.001f)
                forward = Vector3.forward;
            forward.Normalize();

            return _cameraTf.position
                   + forward * _followDistance
                   + Vector3.up * _heightOffset;
        }

        /// <summary>카메라를 바라보는 방향(Y축 반전 없이)을 반환한다.</summary>
        private Quaternion CalcTargetRotation()
        {
            Vector3 dir = transform.position - _cameraTf.position;
            if (dir.sqrMagnitude < 0.0001f) return transform.rotation;
            return Quaternion.LookRotation(dir);
        }
    }
}
