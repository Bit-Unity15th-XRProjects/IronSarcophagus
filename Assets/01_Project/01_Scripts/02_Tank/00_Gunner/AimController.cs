using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;

/*
**Unity 에디터에서 연결하는 법**

1. 조준경 역할의 GameObject에 `AimController` 컴포넌트 추가
2. Inspector 설정:
   - `Turret Yaw Transform` → 포탑 좌우 회전 오브젝트
   - `Barrel Pitch Transform` → 포신 상하 회전 오브젝트
   - `Aim Input Action` → XR Input Actions에서 thumbstick 축 연결
3. 발사 버튼의 UnityEvent → `AimController.TryFire()` 연결

---

**LJY(GunnerHUD)와 3/13 합의할 내용**

현재 HUD에 노출되는 데이터:
*/
namespace IronSarcophagus.Tank.Gunner
{
    /// <summary>
    /// 포수 조준 컨트롤러.
    /// XR 컨트롤러 입력을 받아 조준경 Transform을 회전시키고,
    /// GunnerHUD 및 FireSystem에 필요한 데이터/이벤트를 제공한다.
    /// </summary>
    public class AimController : NetworkBehaviour
    {
        // ─────────────────────────────────────────────────
        // Inspector
        // ─────────────────────────────────────────────────
        [Header("References")]
        [Tooltip("회전시킬 조준경 Transform (포탑 수평 + 포신 수직 별도 설정 가능)")]
        [SerializeField] private Transform _turretYawTransform;   // 수평 회전 (좌우)
        [SerializeField] private Transform _barrelPitchTransform; // 수직 회전 (상하)

        [Header("Input Actions")]
        [SerializeField] private InputActionReference _aimInputAction; // XR thumbstick / 조준 축

        [Header("Sensitivity")]
        [SerializeField] private float _yawSpeed   = 30f; // 수평 회전 속도 (도/초)
        [SerializeField] private float _pitchSpeed = 20f; // 수직 회전 속도 (도/초)

        [Header("Clamp")]
        [SerializeField] private float _pitchMin = -10f;  // 포신 최소 각도
        [SerializeField] private float _pitchMax =  25f;  // 포신 최대 각도

        // ─────────────────────────────────────────────────
        // Public — HUD / FireSystem 이 읽는 데이터
        //   (3/13 LJY 합의 후 인터페이스 확정)
        // ─────────────────────────────────────────────────

        /// <summary>현재 포탑 수평 각도 (도). GunnerHUD가 읽는다.</summary>
        public float CurrentYaw   { get; private set; }

        /// <summary>현재 포신 수직 각도 (도). GunnerHUD가 읽는다.</summary>
        public float CurrentPitch { get; private set; }

        /// <summary>장전 완료 상태. FireSystem에서 설정, HUD가 읽는다.</summary>
        public bool IsLoaded { get; set; } = false;

        /// <summary>
        /// 발사 요청 이벤트. FireSystem이 구독한다.
        ///   TODO (3/13 합의): 인자 타입 확정 (탄종 enum 등 추가 가능)
        /// </summary>
        public event Action OnFireRequested;

        // ─────────────────────────────────────────────────
        // Private
        // ─────────────────────────────────────────────────
        private Vector2 _aimInput;

        // ─────────────────────────────────────────────────
        // Unity Lifecycle
        // ─────────────────────────────────────────────────
        private void OnEnable()
        {
            if (_aimInputAction != null)
                _aimInputAction.action.Enable();
        }

        private void OnDisable()
        {
            if (_aimInputAction != null)
                _aimInputAction.action.Disable();
        }

        private void Update()
        {
            ReadInput();
            RotateTurret();

#if UNITY_EDITOR
            // New Input System 키보드 API 사용 (레거시 Input.GetKey는 이 프로젝트에서 동작 안 함)
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
            {
                // 방향키: 포탑(좌우) / 포신(상하) 회전
                float keyYaw   = (kb.rightArrowKey.isPressed ? 1f : 0f)
                               - (kb.leftArrowKey.isPressed  ? 1f : 0f);
                float keyPitch = (kb.downArrowKey.isPressed  ? 1f : 0f)
                               - (kb.upArrowKey.isPressed    ? 1f : 0f);

                CurrentYaw += keyYaw * _yawSpeed * Time.deltaTime;
                if (_turretYawTransform != null)
                    _turretYawTransform.localRotation = Quaternion.Euler(0f, CurrentYaw, 0f);

                CurrentPitch += keyPitch * _pitchSpeed * Time.deltaTime;
                CurrentPitch  = Mathf.Clamp(CurrentPitch, _pitchMin, _pitchMax);
                if (_barrelPitchTransform != null)
                    _barrelPitchTransform.localRotation = Quaternion.Euler(CurrentPitch, 0f, 0f);

                // 스페이스: 강제 장전 + 발사
                if (kb.spaceKey.wasPressedThisFrame)
                {
                    IsLoaded = true;
                    TryFire();
                }
            }
#endif
        }

        // ─────────────────────────────────────────────────
        // Input
        // ─────────────────────────────────────────────────
        private void ReadInput()
        {
            if (_aimInputAction != null)
                _aimInput = _aimInputAction.action.ReadValue<Vector2>();
        }

        // ─────────────────────────────────────────────────
        // Rotation
        // ─────────────────────────────────────────────────
        private void RotateTurret()
        {
            // 수평 (Yaw)
            CurrentYaw += _aimInput.x * _yawSpeed * Time.deltaTime;
            if (_turretYawTransform != null)
                _turretYawTransform.localRotation = Quaternion.Euler(0f, CurrentYaw, 0f);

            // 수직 (Pitch) — 각도 제한
            CurrentPitch -= _aimInput.y * _pitchSpeed * Time.deltaTime;
            CurrentPitch  = Mathf.Clamp(CurrentPitch, _pitchMin, _pitchMax);
            if (_barrelPitchTransform != null)
                _barrelPitchTransform.localRotation = Quaternion.Euler(CurrentPitch, 0f, 0f);
        }

        // ─────────────────────────────────────────────────
        // Public API
        // ─────────────────────────────────────────────────

        /// <summary>
        /// 발사 버튼 입력 시 호출 (XR Interaction → UnityEvent 또는 InputAction으로 연결).
        /// 장전 완료 상태일 때만 OnFireRequested 이벤트 발생.
        /// </summary>
        public void TryFire()
        {
            if (!IsLoaded) return;
            OnFireRequested?.Invoke();
        }

        /// <summary>
        /// 포탑 각도를 즉시 지정값으로 리셋 (씬 초기화 등에서 사용).
        /// </summary>
        public void ResetAim(float yaw = 0f, float pitch = 0f)
        {
            CurrentYaw   = yaw;
            CurrentPitch = pitch;
        }
    }
}
