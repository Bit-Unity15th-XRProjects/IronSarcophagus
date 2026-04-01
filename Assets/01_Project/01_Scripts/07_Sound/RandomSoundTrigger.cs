// ============================================================
// RandomSoundTrigger — 랜덤 주기로 효과음을 재생하는 컴포넌트
//
// [에디터 셋업]
//   1. 소리를 낼 GameObject에 Add Component
//   2. Inspector 설정
//      ┌─ Sound Data ────────────────────────────────────────┐
//      │  Data         : 재생할 SoundData 에셋               │
//      │  Min Interval : 재생 최소 간격 (초)                 │
//      │  Max Interval : 재생 최대 간격 (초)                 │
//      │  Use 2D       : true = PlayUI (2D), false = PlayAt  │
//      └─────────────────────────────────────────────────────┘
//
// [용도]
//   SFX_TankInsidePress — 탱크 내부 공압음 랜덤 주기 재생
//   기타 산발적으로 재생되는 ambient 효과음 일반화
// ============================================================

using System.Collections;
using UnityEngine;

namespace IronSarcophagus.Sound
{
    public class RandomSoundTrigger : MonoBehaviour
    {
        [Header("Sound")]
        [SerializeField] private SoundData _data;

        [Header("Interval")]
        [Tooltip("재생 최소 간격 (초)")]
        [SerializeField] private float _minInterval = 8f;
        [Tooltip("재생 최대 간격 (초)")]
        [SerializeField] private float _maxInterval = 20f;

        [Header("Playback")]
        [Tooltip("true = 2D (PlayUI), false = 3D (PlayAt, 이 오브젝트 위치 기준)")]
        [SerializeField] private bool _use2D = true;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void OnEnable()
        {
            if (_data != null)
                StartCoroutine(TriggerLoop());
        }

        private void OnDisable()
        {
            StopAllCoroutines();
        }

        // ─── 루프 ─────────────────────────────────────────────────
        private IEnumerator TriggerLoop()
        {
            while (true)
            {
                yield return new WaitForSeconds(Random.Range(_minInterval, _maxInterval));

                if (SoundManager.Instance == null || _data == null) continue;

                if (_use2D)
                    SoundManager.Instance.PlayUI(_data);
                else
                    SoundManager.Instance.PlayAt(_data, transform.position);
            }
        }
    }
}
