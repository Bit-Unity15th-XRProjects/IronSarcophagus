// ============================================================
// SoundManager — AudioSource 풀 기반 사운드 매니저 (로컬 싱글턴)
//
// [에디터 셋업]
//   1. 씬 또는 DontDestroyOnLoad 오브젝트에 Add Component
//   2. Pool Size : 동시 재생 최대 수 (기본 24)
//
// [AudioMixer 그룹 설정 — VRMPAssets/Audio/Main.mixer]
//   Unity 에디터에서 Main.mixer 열어 그룹 구성:
//     Master
//     ├── Ambient  (환경음 — 바람, 포격 원거리음, 실내 기계음 등)
//     ├── SFX      (전투 효과음 — 발사, 폭발, 피격)
//     └── UI       (UI 효과음 — 버튼 클릭 등)
//   각 SoundData 에셋의 MixerGroup 필드에 해당 그룹 드래그
//
// [사용법]
//   SoundManager.Instance.PlayAt(data, worldPos);                          // 3D 효과음 1회 (SFX)
//   SoundManager.Instance.PlayUI(data);                                    // 2D UI 효과음 1회
//   SoundManager.Instance.PlayUI2DWithFadeOut(data, playDur, fadeTime);    // 2D 효과음 — 일정 시간 후 페이드 아웃
//   SoundManager.Instance.PlayLooped(data, worldPos);                      // 루프 (엔진음 등)
//   SoundManager.Instance.Stop(audioSource);                               // 루프 정지
//   SoundManager.Instance.PlayAmbient(data, channel);                      // 환경음 (채널 0 또는 1)
//   SoundManager.Instance.StopAmbient(channel);                            // 특정 채널 정지
//   SoundManager.Instance.StopAllAmbient();                                // 환경음 전체 정지
// ============================================================

using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace IronSarcophagus.Sound
{
    public class SoundManager : MonoBehaviour
    {
        // ─── 싱글턴 ──────────────────────────────────────────────
        public static SoundManager Instance { get; private set; }

        // ─── Inspector ───────────────────────────────────────────
        [Header("Pool")]
        [Tooltip("동시 재생 가능한 AudioSource 최대 수 (환경음 채널 제외)")]
        [SerializeField] private int _poolSize = 24;

        // ─── 풀 ──────────────────────────────────────────────────
        private readonly Queue<AudioSource> _pool = new();
        private readonly HashSet<AudioSource> _active = new();

        // ─── 환경음 전용 채널 (최대 2개 동시) ────────────────────
        private const int AmbientChannelCount = 2;
        private AudioSource[] _ambientChannels;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            BuildPool();
            BuildAmbientChannels();
        }

        private void BuildPool()
        {
            for (int i = 0; i < _poolSize; i++)
            {
                var go = new GameObject($"AudioSource_{i:00}");
                go.transform.SetParent(transform);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                _pool.Enqueue(src);
            }
        }

        private void BuildAmbientChannels()
        {
            _ambientChannels = new AudioSource[AmbientChannelCount];
            for (int i = 0; i < AmbientChannelCount; i++)
            {
                var go = new GameObject($"Ambient_{i}");
                go.transform.SetParent(transform);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0f; // 환경음은 2D (전방향)
                src.loop = true;
                _ambientChannels[i] = src;
            }
        }

        // ─── 공개 API — 효과음 ───────────────────────────────────

        /// <summary>worldPosition 위치에 3D 사운드를 1회 재생합니다.</summary>
        public void PlayAt(SoundData data, Vector3 worldPosition)
        {
            if (data == null) return;
            var src = Rent();
            if (src == null) return;

            Apply3D(src, data, worldPosition);
            src.loop = false;
            src.Play();

            StartCoroutine(ReturnAfterPlay(src));
        }

        /// <summary>2D UI 사운드를 1회 재생합니다.</summary>
        public void PlayUI(SoundData data)
        {
            if (data == null) return;
            var src = Rent();
            if (src == null) return;

            Apply2D(src, data);
            src.loop = false;
            src.Play();

            StartCoroutine(ReturnAfterPlay(src));
        }

        /// <summary>
        /// 2D 사운드를 재생하다가 playDuration 후 fadeTime 동안 페이드 아웃합니다.
        /// 위치 고정 효과음 (피격 진동 등) 에 사용합니다.
        /// </summary>
        /// <param name="data">SoundData 에셋</param>
        /// <param name="playDuration">페이드 시작 전 풀 볼륨 재생 시간 (초)</param>
        /// <param name="fadeTime">페이드 아웃에 걸리는 시간 (초)</param>
        public void PlayUI2DWithFadeOut(SoundData data, float playDuration, float fadeTime)
        {
            if (data == null) return;
            var src = Rent();
            if (src == null) return;

            Apply2D(src, data);
            src.loop = false;
            src.Play();

            StartCoroutine(FadeOutAndReturn(src, playDuration, fadeTime));
        }

        /// <summary>
        /// 루프 사운드를 재생합니다 (엔진음 등 컨트롤러가 관리하는 경우).
        /// 반환된 AudioSource를 Stop()에 전달해 중지하세요.
        /// </summary>
        public AudioSource PlayLooped(SoundData data, Vector3 worldPosition)
        {
            if (data == null) return null;
            var src = Rent();
            if (src == null) return null;

            Apply3D(src, data, worldPosition);
            src.loop = true;
            src.Play();

            return src;
        }

        /// <summary>루프 AudioSource를 풀로 반환하고 정지합니다.</summary>
        public void Stop(AudioSource src)
        {
            if (src == null) return;
            src.Stop();
            Return(src);
        }

        // ─── 공개 API — 환경음 ───────────────────────────────────

        /// <summary>
        /// 환경음을 지정 채널에 재생합니다.
        /// channel : 0 또는 1 (동시에 2개까지 가능)
        /// 같은 채널에 이미 재생 중이면 교체됩니다.
        /// </summary>
        public void PlayAmbient(SoundData data, int channel = 0)
        {
            if (data == null) return;
            if (channel < 0 || channel >= AmbientChannelCount)
            {
                Debug.LogWarning($"[SoundManager] Ambient 채널 범위 초과: {channel}");
                return;
            }

            var src = _ambientChannels[channel];
            src.clip = data.GetRandomClip();
            src.volume = data.Volume;
            src.pitch = 1f + Random.Range(-data.PitchVariance, data.PitchVariance);
            src.outputAudioMixerGroup = data.MixerGroup;
            src.Play();
        }

        /// <summary>지정 채널의 환경음을 정지합니다.</summary>
        public void StopAmbient(int channel = 0)
        {
            if (channel < 0 || channel >= AmbientChannelCount) return;
            _ambientChannels[channel].Stop();
        }

        /// <summary>모든 환경음 채널을 정지합니다.</summary>
        public void StopAllAmbient()
        {
            foreach (var src in _ambientChannels)
                src.Stop();
        }

        // ─── 내부 헬퍼 ───────────────────────────────────────────

        private void Apply3D(AudioSource src, SoundData data, Vector3 pos)
        {
            src.transform.position = pos;
            src.clip = data.GetRandomClip();
            src.volume = data.Volume;
            src.pitch = 1f + Random.Range(-data.PitchVariance, data.PitchVariance);
            src.spatialBlend = 1f;
            src.minDistance = data.MinDistance;
            src.maxDistance = data.MaxDistance;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.outputAudioMixerGroup = data.MixerGroup;
        }

        private void Apply2D(AudioSource src, SoundData data)
        {
            src.transform.localPosition = Vector3.zero;
            src.clip = data.GetRandomClip();
            src.volume = data.Volume;
            src.pitch = 1f + Random.Range(-data.PitchVariance, data.PitchVariance);
            src.spatialBlend = 0f;
            src.outputAudioMixerGroup = data.MixerGroup;
        }

        private AudioSource Rent()
        {
            if (_pool.Count == 0)
            {
                Debug.LogWarning("[SoundManager] 풀 고갈 — 사운드 스킵됨");
                return null;
            }
            var src = _pool.Dequeue();
            _active.Add(src);
            return src;
        }

        private void Return(AudioSource src)
        {
            if (src == null) return;
            src.clip = null;
            src.loop = false;
            _active.Remove(src);
            _pool.Enqueue(src);
        }

        private IEnumerator ReturnAfterPlay(AudioSource src)
        {
            yield return new WaitWhile(() => src.isPlaying);
            Return(src);
        }

        private IEnumerator FadeOutAndReturn(AudioSource src, float playDuration, float fadeTime)
        {
            yield return new WaitForSeconds(playDuration);

            if (!src.isPlaying) { Return(src); yield break; }

            float startVolume = src.volume;
            float elapsed = 0f;
            while (elapsed < fadeTime)
            {
                elapsed += Time.deltaTime;
                src.volume = Mathf.Lerp(startVolume, 0f, elapsed / fadeTime);
                yield return null;
            }

            src.Stop();
            Return(src);
        }
    }
}
