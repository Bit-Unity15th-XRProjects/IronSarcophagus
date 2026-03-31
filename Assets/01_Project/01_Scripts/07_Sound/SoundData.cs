// ============================================================
// SoundData — 사운드 설정 ScriptableObject
//
// [에디터 셋업]
//   Create > IronSarcophagus > SoundData 로 생성
//   Assets/01_Project/04_Sound/Data/ 폴더에 저장 권장
//
// [필드 설명]
//   Clips          : 랜덤 변주용 클립 배열 (하나만 넣어도 됨)
//   Volume         : 기본 볼륨 (0~1)
//   PitchVariance  : 재생마다 ±PitchVariance 범위에서 피치 랜덤화
//   MinDistance    : 3D 사운드 — 이 거리 안은 최대 볼륨
//   MaxDistance    : 3D 사운드 — 이 거리 밖은 무음
//   MixerGroup     : AudioMixer 그룹 (SFX / Engine / UI)
// ============================================================

using UnityEngine;
using UnityEngine.Audio;

namespace IronSarcophagus.Sound
{
    [CreateAssetMenu(fileName = "SoundData", menuName = "IronSarcophagus/SoundData")]
    public class SoundData : ScriptableObject
    {
        [Header("Clips")]
        [Tooltip("랜덤 변주용 클립 배열. 재생 시 무작위로 선택됩니다.")]
        public AudioClip[] Clips;

        [Header("Volume & Pitch")]
        [Range(0f, 1f)]
        public float Volume = 1f;

        [Tooltip("재생마다 ±이 값 범위에서 피치를 랜덤화합니다.")]
        [Range(0f, 0.5f)]
        public float PitchVariance = 0.05f;

        [Header("3D Spatial")]
        [Tooltip("이 거리 안에서는 볼륨 감쇠 없음 (2D UI 사운드는 0으로 설정)")]
        public float MinDistance = 1f;
        public float MaxDistance = 30f;

        [Header("Mixer")]
        [Tooltip("AudioMixerGroup — SFX / Engine / UI 등")]
        public AudioMixerGroup MixerGroup;

        /// <summary>Clips 배열에서 무작위 클립을 반환합니다.</summary>
        public AudioClip GetRandomClip()
        {
            if (Clips == null || Clips.Length == 0) return null;
            return Clips[Random.Range(0, Clips.Length)];
        }
    }
}
