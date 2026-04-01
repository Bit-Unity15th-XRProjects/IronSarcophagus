// ============================================================
// ExhaustVFX — 전차 운행 시 배기가스 VFX 제어
//
// [에디터 셋업]
//   1. Tank 루트 오브젝트에 Add Component
//   2. Inspector 연결
//      - Tank Driver         : TankDriver 컴포넌트
//      - Exhaust Particles   : 배기구 ParticleSystem 배열
//        (여러 배기구 지원 — 모두 등록하면 동일하게 제어됨)
//
// [VFX 파티클 셋업 권장]
//   - Simulation Space : World (배기가스가 공중에 남도록)
//   - Start Speed      : 0.5~2
//   - Start Lifetime   : 1~3
//   - Emission 초기값  : 0 (코드에서 제어)
//   - Stop Action      : None
//
// [조정]
//   Idle Emission Rate  : 정지(공회전) 시 초당 파티클 수. 권장: 3~8
//   Max Emission Rate   : 최고 속도 시 초당 파티클 수. 권장: 20~50
//   Accel Burst Mult    : 급가속 시 순간 배기량 배수. 권장: 1.5~3
//   Smooth Speed        : Emission rate 변화 보간 속도. 클수록 즉각 반응.
// ============================================================

using UnityEngine;

namespace IronSarcophagus.Tank
{
    public class ExhaustVFX : MonoBehaviour
    {
        // ─── Inspector ───────────────────────────────────────────
        [System.Serializable]
        public struct ExhaustPoint
        {
            [Tooltip("배기구 위치 Transform (배기구 소켓 오브젝트)")]
            public Transform      Socket;
            [Tooltip("해당 배기구의 VFX ParticleSystem")]
            public ParticleSystem VFX;
        }

        [Header("References")]
        [SerializeField] private TankDriver      _tankDriver;
        [Tooltip("배기구 목록. 각 항목에 위치 Transform과 VFX를 쌍으로 등록하세요.")]
        [SerializeField] private ExhaustPoint[]  _exhaustPoints;

        [Header("Emission Settings")]
        [Tooltip("정지(공회전) 시 초당 파티클 수. 권장: 3~8")]
        [SerializeField] private float _idleEmissionRate  = 5f;
        [Tooltip("최고 속도 시 초당 파티클 수. 권장: 20~50")]
        [SerializeField] private float _maxEmissionRate   = 35f;
        [Tooltip("급가속 시 순간 배기량 배수. 클수록 급가속 때 연기가 많이 남. 권장: 1.5~3")]
        [SerializeField] private float _accelBurstMult    = 2f;
        [Tooltip("Emission rate 변화 보간 속도. 클수록 즉각 반응, 작을수록 부드럽게 변화.")]
        [SerializeField] private float _smoothSpeed       = 4f;

        // ─── 런타임 ──────────────────────────────────────────────
        private float _currentRate;
        private float _prevSpeed;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void Start()
        {
            if (_exhaustPoints == null) return;
            foreach (var ep in _exhaustPoints)
            {
                if (ep.VFX == null) continue;
                // VFX 위치를 소켓에 맞춤 (소켓이 지정된 경우)
                if (ep.Socket != null)
                    ep.VFX.transform.position = ep.Socket.position;
                if (!ep.VFX.isPlaying) ep.VFX.Play();
            }
        }

        private void Update()
        {
            if (_tankDriver == null || _exhaustPoints == null) return;

            float speed    = Mathf.Abs(_tankDriver.CurrentSpeed);
            float maxSpeed = _tankDriver.MaxSpeed > 0f ? _tankDriver.MaxSpeed : 1f;
            float ratio    = speed / maxSpeed;

            // 가속도 감지 → 급가속 부스트
            float accel      = Mathf.Abs(speed - _prevSpeed) / Time.deltaTime;
            float burstRatio = Mathf.Clamp01(accel / maxSpeed);
            float burst      = burstRatio * (_accelBurstMult - 1f);

            float targetRate = Mathf.Lerp(_idleEmissionRate, _maxEmissionRate, ratio) * (1f + burst);
            _currentRate     = Mathf.Lerp(_currentRate, targetRate, Time.deltaTime * _smoothSpeed);
            _prevSpeed       = speed;

            foreach (var ep in _exhaustPoints)
            {
                if (ep.VFX == null) continue;
                var emission = ep.VFX.emission;
                emission.rateOverTime = _currentRate;
            }
        }
    }
}
