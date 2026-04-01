// ============================================================
// DisplayAudioController — 전차 내부 디스플레이 외부음 컨트롤러
//
// [에디터 셋업]
//   1. 디스플레이 GameObject에 Add Component
//   2. Inspector 연결
//      - Natural Sound     : SD_Ambient_Nature 연결
//      - Cutoff Frequency  : 800 (기본값, 낮을수록 더 먹먹)
//      - Volume Scale      : 0.8 (기본값)
//
// [동작]
//   - 씬 시작 시 자연음을 3D 루프로 재생
//   - Ambient 믹서 그룹 우회 → Exterior 스냅샷에서도 소거되지 않음
//   - AudioLowPassFilter 로 디스플레이 스피커 특유의 먹먹한 질감 연출
//   - Logarithmic 롤오프 → 청취자가 디스플레이에서 멀어질수록 빠르게 감쇠
//
// [사운드 조정 방법]
//   ● 전체 볼륨 키우기/줄이기
//       Inspector > Volume Scale 값 조정 (0~1)
//       또는 SoundData 에셋 > Volume 필드 조정
//   ● 거리 감쇠 속도 조정
//       SoundData 에셋 > Min Distance : 이 반경 안에서는 최대 볼륨 유지
//                                       값이 작을수록 가까이 있어야 크게 들림
//       SoundData 에셋 > Max Distance : 이 거리 밖은 완전 무음
//                                       값이 작을수록 멀리서 빠르게 사라짐
//       (Logarithmic 롤오프이므로 Min~Max 사이에서 급격히 감쇠함)
//   ● 먹먹함(로우패스) 조정
//       Inspector > Cutoff Frequency 조정
//       낮을수록 고주파가 차단되어 더 먹먹하게 들림 (권장 범위: 500~1200 Hz)
//
// [설계 의도]
//   인테리어 내 디스플레이는 외부 카메라 피드를 보여주므로
//   외부 자연음이 작고 먹먹하게 들려야 한다.
//   Ambient 그룹과 분리함으로써 드라이버 외부 스냅샷 전환 시에도
//   이 소리는 유지된다.
// ============================================================

using UnityEngine;

namespace IronSarcophagus.Sound
{
    [RequireComponent(typeof(AudioSource))]
    [RequireComponent(typeof(AudioLowPassFilter))]
    public class DisplayAudioController : MonoBehaviour
    {
        [Header("Sound")]
        [Tooltip("디스플레이를 통해 들리는 외부 자연음 SoundData (SD_Ambient_Nature 권장)")]
        [SerializeField] private SoundData _naturalSound;

        [Header("Filter Settings")]
        [Tooltip("LowPass 컷오프 주파수 (Hz). 낮을수록 더 먹먹하게 들림. 권장: 600~1000")]
        [SerializeField] private float _cutoffFrequency = 800f;
        [Tooltip("디스플레이 스피커 음량 배율 (0~1). SoundData.Volume에 곱해서 최종 볼륨 결정.")]
        [SerializeField, Range(0f, 1f)] private float _volumeScale = 0.8f;

        private AudioSource         _source;
        private AudioLowPassFilter  _lowPass;

        private void Awake()
        {
            _source  = GetComponent<AudioSource>();
            _lowPass = GetComponent<AudioLowPassFilter>();
        }

        private void Start()
        {
            if (_naturalSound == null) return;

            var clip = _naturalSound.GetRandomClip();
            if (clip == null) return;

            _source.clip         = clip;
            _source.volume       = _naturalSound.Volume * _volumeScale;
            _source.pitch        = 1f;
            _source.spatialBlend = 1f;                      // 3D — 디스플레이 위치에서 들림
            _source.minDistance  = _naturalSound.MinDistance;
            _source.maxDistance  = _naturalSound.MaxDistance;
            _source.rolloffMode  = AudioRolloffMode.Logarithmic;  // 거리에 따라 빠르게 감쇠
            _source.loop         = true;
            _source.outputAudioMixerGroup = null;           // Master 직결 (Exterior 스냅샷 Ambient 볼륨 무관)
            _lowPass.cutoffFrequency = _cutoffFrequency;

            _source.Play();
        }
    }
}
