// ============================================================
// TankShakeController — 발사 및 피격 시 인테리어 진동 연출
//
// [에디터 셋업]
//   1. Tank 루트 오브젝트에 Add Component
//   2. Inspector 연결
//      - Aim Controller : AimController 컴포넌트
//      - Tank Status    : TankStatus 컴포넌트
//      - Interior Root  : 진동시킬 인테리어 루트 Transform
//        ※ VR 카메라(XR Origin)가 아닌 인테리어 지오메트리 루트를 지정하세요.
//           카메라를 흔들면 멀미가 유발됩니다.
//
// [진동 조정]
//   Fire Shake Magnitude  : 발사 진동 위치 강도 (m). VR 권장: 0.005~0.02
//   Fire Shake Rotation   : 발사 진동 회전 강도 (도). 권장: 0.1~0.5
//   Fire Shake Duration   : 발사 진동 지속 시간 (초)
//   Hit Shake Magnitude   : 피격 진동 위치 강도 (m)
//   Hit Shake Rotation    : 피격 진동 회전 강도 (도)
//   Hit Shake Duration    : 피격 진동 지속 시간 (초)
//   Shake Frequency       : 진동 빈도 (Hz). 높을수록 빠른 떨림. 권장: 20~40
// ============================================================

using System.Collections;
using IronSarcophagus.Core;
using IronSarcophagus.Tank.Gunner;
using UnityEngine;

namespace IronSarcophagus.Tank
{
    public class TankShakeController : MonoBehaviour
    {
        // ─── Inspector ───────────────────────────────────────────
        [Header("References")]
        [SerializeField] private AimController _aimController;
        [SerializeField] private TankStatus    _tankStatus;
        [Tooltip("진동을 적용할 인테리어 루트 Transform.\n" +
                 "VR 카메라(XR Origin)가 아닌 인테리어 지오메트리 루트를 지정하세요.")]
        [SerializeField] private Transform     _interiorRoot;

        [Header("Fire Shake")]
        [Tooltip("발사 시 위치 진동 강도 (m). VR 멀미 방지를 위해 0.005~0.02 권장.")]
        [SerializeField] private float _fireShakeMagnitude = 0.01f;
        [Tooltip("발사 시 회전 진동 강도 (도). 0.1~0.5 권장.")]
        [SerializeField] private float _fireShakeRotation  = 0.2f;
        [Tooltip("발사 진동 지속 시간 (초).")]
        [SerializeField] private float _fireShakeDuration  = 0.3f;

        [Header("Hit Shake")]
        [Tooltip("피격 시 위치 진동 강도 (m).")]
        [SerializeField] private float _hitShakeMagnitude  = 0.015f;
        [Tooltip("피격 시 회전 진동 강도 (도).")]
        [SerializeField] private float _hitShakeRotation   = 0.3f;
        [Tooltip("피격 진동 지속 시간 (초).")]
        [SerializeField] private float _hitShakeDuration   = 0.4f;

        [Header("Shake Settings")]
        [Tooltip("진동 빈도 (Hz). 높을수록 빠른 떨림. 권장: 20~40")]
        [SerializeField] private float _shakeFrequency     = 30f;

        // ─── 런타임 ──────────────────────────────────────────────
        private Vector3    _originLocalPos;
        private Quaternion _originLocalRot;
        private Coroutine  _shakeCoroutine;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void OnEnable()
        {
            if (_aimController != null)
                _aimController.OnFireRequested += OnFire;
            if (_tankStatus != null)
                _tankStatus.OnPartDamaged += OnHit;
        }

        private void OnDisable()
        {
            if (_aimController != null)
                _aimController.OnFireRequested -= OnFire;
            if (_tankStatus != null)
                _tankStatus.OnPartDamaged -= OnHit;
        }

        private void Start()
        {
            if (_interiorRoot != null)
            {
                _originLocalPos = _interiorRoot.localPosition;
                _originLocalRot = _interiorRoot.localRotation;
            }
        }

        // ─── 이벤트 핸들러 ────────────────────────────────────────
        private void OnFire()
            => TriggerShake(_fireShakeMagnitude, _fireShakeRotation, _fireShakeDuration);

        private void OnHit(TankPart part, Vector3 hitNormal)
            => TriggerShake(_hitShakeMagnitude, _hitShakeRotation, _hitShakeDuration);

        // ─── 진동 ─────────────────────────────────────────────────
        private void TriggerShake(float magnitude, float rotationDeg, float duration)
        {
            if (_interiorRoot == null) return;
            if (_shakeCoroutine != null) StopCoroutine(_shakeCoroutine);
            _shakeCoroutine = StartCoroutine(ShakeCoroutine(magnitude, rotationDeg, duration));
        }

        private IEnumerator ShakeCoroutine(float magnitude, float rotationDeg, float duration)
        {
            float elapsed = 0f;
            float period  = 1f / Mathf.Max(_shakeFrequency, 1f);

            while (elapsed < duration)
            {
                float decay = 1f - (elapsed / duration);   // 시간에 따라 선형 감쇠
                float m     = magnitude   * decay;
                float r     = rotationDeg * decay;

                _interiorRoot.localPosition = _originLocalPos + Random.insideUnitSphere * m;
                _interiorRoot.localRotation = _originLocalRot *
                    Quaternion.Euler(
                        Random.Range(-r, r),
                        Random.Range(-r, r),
                        Random.Range(-r, r));

                elapsed += period;
                yield return new WaitForSeconds(period);
            }

            // 원위치 복원
            _interiorRoot.localPosition = _originLocalPos;
            _interiorRoot.localRotation = _originLocalRot;
            _shakeCoroutine = null;
        }
    }
}
