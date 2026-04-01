// ============================================================
// TankSoundController — 탱크 로컬 사운드 컨트롤러
//
// [에디터 셋업]
//   1. Tank 루트 오브젝트에 Add Component
//   2. Inspector 연결
//      ┌─ References ────────────────────────────────────────┐
//      │  Aim Controller  : AimController 컴포넌트           │
//      │  Fire System     : FireSystem 컴포넌트              │
//      │  Tank Status     : TankStatus 컴포넌트              │
//      │  Tank Driver     : TankDriver 컴포넌트              │
//      │  Interior Root   : VR 인테리어 루트 Transform       │
//      └─────────────────────────────────────────────────────┘
//      ┌─ Sound Data ──────────────────────────────────────────────────────────┐
//      │  Fire Sound Inside    : 발사음 — 포수/장전수 내부 시점 (2D)           │
//      │  Fire Sound Outside   : 발사음 — 드라이버 시점 (3D, 포구 위치 기준)   │
//      │  Shell Load Sound     : 장전음 (2D)                                   │
//      │  Impact Sound         : 착탄 폭발음 — 드라이버 시점 3D               │
//      │  Impact Sound Display : 착탄 폭발음 — 포수 디스플레이 시점 2D        │
//      │                         (미설정 시 Impact Sound로 폴백)               │
//      │  Engine Sound         : 엔진 루프 SoundData                           │
//      │  Hit Sound            : 피격 진동음 SoundData (2D, 페이드 아웃)       │
//      └──────────────────────────────────────────────────────────────────────┘
//
// [동작]
//   - AimController.OnFireRequested 구독 → 로컬 역할(Gunner/Other) 기반 발사음 선택
//   - AimController.OnLoadedChanged  구독 → 장전 완료 시 장전음 재생 (2D)
//   - FireSystem.OnImpact 구독 → 착탄 위치 폭발음
//   - TankStatus.OnPartDamaged 구독 → 피격음 (부위+방향 → 인테리어 내 위치 매핑)
//   - TankDriver.CurrentSpeed 폴링 → 엔진음 pitch/volume 제어
//
//   NetworkBehaviour 불필요 — NetworkVariable 이벤트 및 값만 읽음
// ============================================================

using IronSarcophagus.Core;
using IronSarcophagus.Network;
using IronSarcophagus.Tank;
using IronSarcophagus.Tank.Gunner;
using UnityEngine;
using UnityEngine.Audio;

namespace IronSarcophagus.Sound
{
    public class TankSoundController : MonoBehaviour
    {
        // ─── Inspector ───────────────────────────────────────────
        [Header("References")]
        [SerializeField] private AimController _aimController;
        [SerializeField] private FireSystem    _fireSystem;
        [SerializeField] private TankStatus    _tankStatus;
        [SerializeField] private TankDriver    _tankDriver;
        [Tooltip("VR 인테리어 루트 Transform. 피격음 재생 위치 계산 기준.")]
        [SerializeField] private Transform     _interiorRoot;

        [Header("Hit Sound Settings")]
        [Tooltip("인테리어 중심에서 피격음 재생 위치까지의 반경 (m) — 방향 매핑에만 사용, 진동음은 중앙 고정")]
        [SerializeField] private float _interiorHitRadius = 0.5f;
        [Tooltip("피격 진동음 풀 볼륨 재생 시간 (초). 이 시간 이후 페이드 아웃 시작.")]
        [SerializeField] private float _hitPlayDuration = 1f;
        [Tooltip("피격 진동음 페이드 아웃 시간 (초).")]
        [SerializeField] private float _hitFadeTime = 0.5f;

        [Header("Audio Space")]
        [Tooltip("인테리어 공간 AudioMixerSnapshot (핸들 미사용 시 적용)")]
        [SerializeField] private AudioMixerSnapshot _interiorSnapshot;
        [Tooltip("외부 시점 AudioMixerSnapshot (핸들 Grab 시 적용 — Ambient 소거/리버브)")]
        [SerializeField] private AudioMixerSnapshot _exteriorSnapshot;
        [Tooltip("공간 전환 페이드 시간 (초)")]
        [SerializeField] private float _audioSpaceTransitionTime = 0.3f;

        [Header("Sound Data")]
        [Tooltip("발사음 — 포수(Gunner) 내부 시점 (2D 재생 — 인테리어 공간 기준)")]
        [SerializeField] private SoundData _fireSoundInside;
        [Tooltip("발사음 — 드라이버 시점 (3D — 포구 위치 기준)")]
        [SerializeField] private SoundData _fireSoundOutside;
        [Tooltip("장전음 — 약실에 탄 삽입 시 (2D)")]
        [SerializeField] private SoundData _shellLoadSound;
        [Tooltip("착탄 폭발음 — 드라이버 시점용 3D. 볼륨/거리는 SoundData에서 조정.")]
        [SerializeField] private SoundData _impactSound;
        [Tooltip("착탄 폭발음 — 포수 디스플레이 시점용 2D. 3D가 인테리어 공간에 닿지 않으므로 별도 지정. " +
                 "볼륨은 SoundData.Volume으로 조정.")]
        [SerializeField] private SoundData _impactSoundDisplay;
        [SerializeField] private SoundData _engineSound;
        [SerializeField] private SoundData _hitSound;
        [Tooltip("인테리어 엔진 진동 환경음 (Ambient 채널 0 — Exterior 스냅샷에서 자동 소거)")]
        [SerializeField] private SoundData _interiorEngineAmbient;
        [Tooltip("인테리어 환기팬 환경음 (Ambient 채널 1 — Exterior 스냅샷에서 자동 소거)")]
        [SerializeField] private SoundData _interiorFanAmbient;

        [Header("Engine Tuning")]
        [Tooltip("최고 속도에서의 엔진 pitch 배수")]
        [SerializeField] private float _engineMaxPitch = 2f;
        [Tooltip("정지 시 엔진 최소 pitch")]
        [SerializeField] private float _engineMinPitch = 0.6f;
        [Tooltip("pitch/volume 보간 속도")]
        [SerializeField] private float _engineSmoothSpeed = 3f;

        // ─── 런타임 ──────────────────────────────────────────────
        private AudioSource _engineSource;
        private float       _maxSpeed;

        // ─── 생애주기 ─────────────────────────────────────────────
        private void OnEnable()
        {
            if (_aimController != null)
            {
                _aimController.OnFireRequested += HandleFire;
                _aimController.OnLoadedChanged += HandleLoaded;
            }

            if (_fireSystem != null)
                _fireSystem.OnImpact += HandleImpact;

            if (_tankStatus != null)
                _tankStatus.OnPartDamaged += HandleHit;

            TankDriver.OnLocalDriveStarted += OnDriveStarted;
            TankDriver.OnLocalDriveStopped += OnDriveStopped;
        }

        private void OnDisable()
        {
            if (_aimController != null)
            {
                _aimController.OnFireRequested -= HandleFire;
                _aimController.OnLoadedChanged -= HandleLoaded;
            }

            if (_fireSystem != null)
                _fireSystem.OnImpact -= HandleImpact;

            if (_tankStatus != null)
                _tankStatus.OnPartDamaged -= HandleHit;

            TankDriver.OnLocalDriveStarted -= OnDriveStarted;
            TankDriver.OnLocalDriveStopped -= OnDriveStopped;

            StopEngine();
            SoundManager.Instance?.StopAllAmbient();
        }

        private void Start()
        {
            _maxSpeed = _tankDriver != null ? _tankDriver.MaxSpeed : 10f;
            StartEngine();
            StartInteriorAmbients();
        }

        private void Update()
        {
            UpdateEngine();
        }

        // ─── 발사음 ──────────────────────────────────────────────

        /// <summary>
        /// AimController.OnFireRequested 구독 핸들러.
        /// 로컬 플레이어 역할에 따라 Inside/Outside 발사음을 선택합니다.
        /// </summary>
        private void HandleFire()
        {
            if (SoundManager.Instance == null) return;

            bool isDriver = RoleSync.Instance?.LocalRole == RoleSync.StationRole.Driver;

            if (isDriver)
            {
                // 드라이버: 외부 시점 3D — 포구 위치 기준
                if (_fireSoundOutside == null) return;
                var muzzlePos = _fireSystem != null && _fireSystem.MuzzleTransform != null
                    ? _fireSystem.MuzzleTransform.position
                    : transform.position;
                SoundManager.Instance.PlayAt(_fireSoundOutside, muzzlePos);
            }
            else
            {
                // 포수/장전수 등 인테리어 시점: 2D 재생
                // PlayAt은 AudioListener(인테리어)와 포구(월드) 거리로 감쇠되어 안 들림
                if (_fireSoundInside != null)
                    SoundManager.Instance.PlayUI(_fireSoundInside);
            }
        }

        /// <summary>
        /// 외부에서 직접 발사음을 트리거할 때 사용합니다 (역할 기반 자동 선택).
        /// </summary>
        public void PlayFireSound(Vector3 muzzlePosition)
        {
            if (SoundManager.Instance == null) return;
            bool isDriver = RoleSync.Instance?.LocalRole == RoleSync.StationRole.Driver;
            if (isDriver)
            {
                if (_fireSoundOutside != null)
                    SoundManager.Instance.PlayAt(_fireSoundOutside, muzzlePosition);
            }
            else
            {
                if (_fireSoundInside != null)
                    SoundManager.Instance.PlayUI(_fireSoundInside);
            }
        }

        // ─── 장전음 ──────────────────────────────────────────────

        /// <summary>
        /// AimController.OnLoadedChanged 구독 핸들러.
        /// loaded = true 일 때만 장전음 재생 (2D — 탱크 내부음).
        /// </summary>
        private void HandleLoaded(bool loaded)
        {
            if (!loaded) return;
            if (SoundManager.Instance == null || _shellLoadSound == null) return;
            SoundManager.Instance.PlayUI(_shellLoadSound);
        }

        // ─── 착탄 ────────────────────────────────────────────────

        private void HandleImpact(DamageInfo info)
        {
            if (SoundManager.Instance == null) return;

            bool isGunner = RoleSync.Instance?.LocalRole == RoleSync.StationRole.Gunner;

            if (isGunner)
            {
                // 포수는 인테리어 공간 — 3D가 닿지 않으므로 디스플레이용 2D 재생
                // Impact Sound Display 미설정 시 기본 impactSound로 폴백
                var displayData = _impactSoundDisplay != null ? _impactSoundDisplay : _impactSound;
                if (displayData != null)
                    SoundManager.Instance.PlayUI(displayData);
            }
            else
            {
                if (_impactSound != null)
                    SoundManager.Instance.PlayAt(_impactSound, info.HitPoint);
            }
        }

        // ─── 피격 ────────────────────────────────────────────────

        private void HandleHit(TankPart part, Vector3 hitNormal)
        {
            if (SoundManager.Instance == null || _hitSound == null) return;
            // 피격 진동음은 방향 불필요 — 2D 중앙 고정으로 재생 후 페이드 아웃
            SoundManager.Instance.PlayUI2DWithFadeOut(_hitSound, _hitPlayDuration, _hitFadeTime);
        }

        /// <summary>
        /// 피격 부위와 월드 공간 법선을 인테리어 내 재생 위치로 변환한다.
        /// hitNormal은 피격면에서 바깥을 향하므로, 탱크 로컬 기준으로 변환하면
        /// 어느 방향에서 맞았는지 알 수 있다.
        /// </summary>
        private Vector3 GetInteriorHitPosition(TankPart part, Vector3 hitNormal)
        {
            Transform origin = _interiorRoot != null ? _interiorRoot : transform;

            // 월드 법선 → 탱크 로컬 방향 (hitNormal이 전방 = 전방 피격)
            Vector3 localDir = transform.InverseTransformDirection(hitNormal);

            // 부위별 수직 오프셋
            float verticalOffset = part switch
            {
                TankPart.Turret or TankPart.Barrel => _interiorHitRadius * 0.5f,
                TankPart.Track                     => -_interiorHitRadius * 0.4f,
                TankPart.Engine                    => -_interiorHitRadius * 0.2f,
                _                                  => 0f
            };

            Vector3 offset = new Vector3(localDir.x, verticalOffset, localDir.z);
            if (offset.sqrMagnitude > 0f)
                offset = offset.normalized * _interiorHitRadius;

            return origin.TransformPoint(offset);
        }

        // ─── 오디오 공간 전환 ──────────────────────────────────────

        /// <summary>
        /// 핸들 Grab → 외부 시점 전환. Exterior 스냅샷으로 페이드.
        /// 인테리어 Ambient가 소거되거나 리버브 처리됨 (스냅샷 설정에 따름).
        /// </summary>
        private void OnDriveStarted()
            => _exteriorSnapshot?.TransitionTo(_audioSpaceTransitionTime);

        /// <summary>
        /// 핸들 Release → 인테리어로 복귀. Interior 스냅샷으로 페이드.
        /// </summary>
        private void OnDriveStopped()
            => _interiorSnapshot?.TransitionTo(_audioSpaceTransitionTime);

        // ─── 인테리어 환경음 ──────────────────────────────────────

        private void StartInteriorAmbients()
        {
            if (SoundManager.Instance == null) return;
            if (_interiorEngineAmbient != null) SoundManager.Instance.PlayAmbient(_interiorEngineAmbient, 0);
            if (_interiorFanAmbient    != null) SoundManager.Instance.PlayAmbient(_interiorFanAmbient,    1);
        }

        // ─── 엔진음 ──────────────────────────────────────────────

        private void StartEngine()
        {
            if (SoundManager.Instance == null || _engineSound == null) return;
            _engineSource = SoundManager.Instance.PlayLooped(_engineSound, transform.position);
        }

        private void StopEngine()
        {
            if (SoundManager.Instance == null || _engineSource == null) return;
            SoundManager.Instance.Stop(_engineSource);
            _engineSource = null;
        }

        private void UpdateEngine()
        {
            if (_engineSource == null || _tankDriver == null) return;

            _engineSource.transform.position = transform.position;

            float speedRatio = _maxSpeed > 0f
                ? Mathf.Abs(_tankDriver.CurrentSpeed) / _maxSpeed
                : 0f;

            float targetPitch  = Mathf.Lerp(_engineMinPitch, _engineMaxPitch, speedRatio);
            float targetVolume = Mathf.Lerp(0.3f, 1f, speedRatio);

            _engineSource.pitch  = Mathf.Lerp(_engineSource.pitch,  targetPitch,  Time.deltaTime * _engineSmoothSpeed);
            _engineSource.volume = Mathf.Lerp(_engineSource.volume, targetVolume, Time.deltaTime * _engineSmoothSpeed);
        }
    }
}
