// ============================================================
// [유니티 설정 방법]
//
// 1. 00_Gunner 산하 임의 오브젝트에 Add Component > GrabLocomotionLock
//
// 2. 인스펙터 설정
//    Grab Target : 잠글 XRGrabInteractable 컴포넌트 연결
//                  (예: 포수석 핸들, 조이스틱 등)
//
// 3. 동작 원리
//    - 지정 오브젝트를 Grab하면 XR Origin 산하의 모든 LocomotionProvider
//      (ContinuousMoveProvider, ContinuousTurnProvider, SnapTurnProvider 등)
//      이 비활성화되어 Thumbstick 이동/회전이 차단됩니다.
//    - 오브젝트를 놓으면 자동으로 다시 활성화됩니다.
//
// 4. 주의
//    - XR Origin의 Locomotion Provider 컴포넌트들이
//      XR Origin 오브젝트 또는 그 하위에 있어야 탐색됩니다.
//    - 멀티플레이 환경에서는 로컬 XROrigin을 가진 인터랙터만 반응합니다.
// ============================================================

using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace IronSarcophagus.Gameplay
{
    /// <summary>
    /// 지정한 XRGrabInteractable을 Grab하는 동안
    /// XR Origin의 Locomotion(Thumbstick 이동/회전)을 잠근다.
    /// </summary>
    public class GrabLocomotionLock : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Grab 시 이동을 잠글 XRGrabInteractable")]
        [SerializeField] private XRGrabInteractable grabTarget;

        // ─────────────────────────────────────────────────
        // Unity Lifecycle
        // ─────────────────────────────────────────────────
        private void OnEnable()
        {
            if (grabTarget == null) return;
            grabTarget.selectEntered.AddListener(OnGrabbed);
            grabTarget.selectExited.AddListener(OnReleased);
        }

        private void OnDisable()
        {
            if (grabTarget == null) return;
            grabTarget.selectEntered.RemoveListener(OnGrabbed);
            grabTarget.selectExited.RemoveListener(OnReleased);
        }

        // ─────────────────────────────────────────────────
        // XR Events
        // ─────────────────────────────────────────────────
        private void OnGrabbed(SelectEnterEventArgs args)
        {
            var origin = args.interactorObject.transform.GetComponentInParent<XROrigin>();
            if (origin == null) return;

            SetLocomotionEnabled(origin, false);
        }

        private void OnReleased(SelectExitEventArgs args)
        {
            var origin = args.interactorObject.transform.GetComponentInParent<XROrigin>();
            if (origin == null) return;

            SetLocomotionEnabled(origin, true);
        }

        // ─────────────────────────────────────────────────
        // Helper
        // ─────────────────────────────────────────────────

        /// <summary>
        /// XR Origin 계층 내의 모든 LocomotionProvider를 일괄 활성/비활성화한다.
        /// includeInactive=true 로 이미 꺼진 컴포넌트도 포함.
        /// </summary>
        private static void SetLocomotionEnabled(XROrigin origin, bool enabled)
        {
            var providers = origin.GetComponentsInChildren<LocomotionProvider>(includeInactive: true);
            foreach (var provider in providers)
                provider.enabled = enabled;
        }
    }
}
