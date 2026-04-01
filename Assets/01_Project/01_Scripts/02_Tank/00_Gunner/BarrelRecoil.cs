// ============================================================
// BarrelRecoil — 사격 시 포신 제퇴(후퇴 → 복원) 연출
//
// [에디터 셋업]
//   1. 포탑 오브젝트 또는 FireSystem이 있는 오브젝트에 Add Component
//   2. Inspector 연결
//      - Aim Controller   : AimController 컴포넌트
//      - Barrel Transform : 제퇴할 포신 오브젝트 Transform
//        (포탑 하위의 포신 메시 오브젝트를 지정. 포탑 자체가 아님에 주의.)
//
// [조정]
//   Recoil Distance : 후퇴 거리 (m). 실제 전차 약 0.2~0.5m. 기본 0.3m.
//   Recoil Speed    : 후퇴 속도 (m/s). 빠를수록 순간적인 충격감. 권장: 6~12
//   Return Speed    : 복원 속도 (m/s). 느릴수록 천천히 복귀. 권장: 1~3
// ============================================================

using UnityEngine;

namespace IronSarcophagus.Tank.Gunner
{
    public class BarrelRecoil : MonoBehaviour
    {
        // ─── Inspector ───────────────────────────────────────────
        [Header("References")]
        [SerializeField] private AimController _aimController;
        [Tooltip("제퇴할 포신 Transform. 포탑 하위 포신 메시 오브젝트를 지정하세요.")]
        [SerializeField] private Transform     _barrelTransform;

        [Header("Recoil Settings")]
        [Tooltip("후퇴 거리 (m, 로컬 -X 방향). 권장: 0.2~0.5")]
        [SerializeField] private float _recoilDistance = 0.3f;
        [Tooltip("후퇴 속도 (m/s). 클수록 순간적인 충격감. 권장: 6~12")]
        [SerializeField] private float _recoilSpeed    = 0.25f;
        [Tooltip("복원 속도 (m/s). 작을수록 천천히 원위치 복귀. 권장: 1~3")]
        [SerializeField] private float _returnSpeed    = 2f;

        // ─── 런타임 ──────────────────────────────────────────────
        private Vector3 _originLocalPos;
        private Vector3 _recoiledLocalPos;

        private enum RecoilState { Idle, Recoiling, Returning }
        private RecoilState _state = RecoilState.Idle;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void OnEnable()
        {
            if (_aimController != null)
                _aimController.OnFireRequested += TriggerRecoil;
        }

        private void OnDisable()
        {
            if (_aimController != null)
                _aimController.OnFireRequested -= TriggerRecoil;
        }

        private void Start()
        {
            if (_barrelTransform != null)
                _originLocalPos = _barrelTransform.localPosition;
        }

        // ─── 제퇴 트리거 ──────────────────────────────────────────
        private void TriggerRecoil()
        {
            if (_barrelTransform == null) return;
            // 복원 중에 재발사해도 즉시 최대 후퇴로 전환
            _recoiledLocalPos = _originLocalPos + Vector3.left * _recoilDistance;
            _state = RecoilState.Recoiling;
        }

        // ─── 업데이트 ─────────────────────────────────────────────
        private void Update()
        {
            if (_barrelTransform == null || _state == RecoilState.Idle) return;

            if (_state == RecoilState.Recoiling)
            {
                _barrelTransform.localPosition = Vector3.MoveTowards(
                    _barrelTransform.localPosition,
                    _recoiledLocalPos,
                    _recoilSpeed * Time.deltaTime);

                if (Vector3.Distance(_barrelTransform.localPosition, _recoiledLocalPos) < 0.001f)
                {
                    _barrelTransform.localPosition = _recoiledLocalPos;
                    _state = RecoilState.Returning;
                }
            }
            else // Returning
            {
                _barrelTransform.localPosition = Vector3.MoveTowards(
                    _barrelTransform.localPosition,
                    _originLocalPos,
                    _returnSpeed * Time.deltaTime);

                if (Vector3.Distance(_barrelTransform.localPosition, _originLocalPos) < 0.001f)
                {
                    _barrelTransform.localPosition = _originLocalPos;
                    _state = RecoilState.Idle;
                }
            }
        }
    }
}
