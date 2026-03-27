// ============================================================
// [유니티 설정 방법]
//
// Tank NetworkObject 하위 아바타 루트 GameObject에 부착.
//
// ─ 아바타 트랜스폼 ─────────────────────────────────────────
//   Head / Left Hand / Right Hand 에 NetworkTransform 불필요.
//   포즈는 NetworkVariable<AvatarPose>로 동기화됨.
//
// ─ 좌표 매핑 기준 ─────────────────────────────────────────
//   Driver Camera Pos : CameraSwitcher._driverCameraPos 와 동일
//   Driver Seat Pos   : CameraSwitcher._driverSeatPos   와 동일
//
// ─ 기존 아바타 비활성화 ─────────────────────────────────────
//   Default Driver Model : 운전 중 비활성화할 기본 모델 (선택)
//
// ─ 동작 원리 ──────────────────────────────────────────────
//   운전 시작 → ServerRpc로 _isActive = true
//             → 모든 클라이언트가 아바타 파츠 활성화
//             (로컬 운전자는 렌더러만 끔 → 1인칭에서 안 보임)
//
//   LateUpdate (로컬 운전자):
//     XROrigin 파츠를 카메라→좌석 좌표로 재매핑
//     → UpdatePoseServerRpc → NetworkVariable 전파
//
//   LateUpdate (원격 클라이언트):
//     NetworkVariable에서 포즈를 읽어 아바타에 적용
// ============================================================

using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace IronSarcophagus.Tank
{
    /// <summary>
    /// 운전 중 다른 클라이언트에게 보이는 운전자 더미 아바타.
    ///
    /// 로컬 운전자의 XROrigin 파츠 위치를 _driverCameraPos 기준으로 역산한 뒤
    /// _driverSeatPos 기준으로 재매핑하여 좌석에 앉은 것처럼 보이게 한다.
    /// NetworkVariable로 포즈를 동기화하므로 아바타 파츠에 NetworkTransform이 필요 없다.
    /// </summary>
    public class DriverAvatar : NetworkBehaviour
    {
        [Header("아바타 트랜스폼")]
        [SerializeField] private Transform _head;
        [SerializeField] private Transform _leftHand;
        [SerializeField] private Transform _rightHand;

        [Header("좌표 매핑 기준")]
        [Tooltip("CameraSwitcher._driverCameraPos 와 동일한 Transform")]
        [SerializeField] private Transform _driverCameraPos;
        [Tooltip("CameraSwitcher._driverSeatPos 와 동일한 Transform")]
        [SerializeField] private Transform _driverSeatPos;

        // ── 네트워크 변수 ────────────────────────────────────
        private readonly NetworkVariable<bool> _isActive = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<AvatarPose> _pose = new(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        // ── 로컬 상태 ───────────────────────────────────────
        private Transform _headOrigin;
        private Transform _leftHandOrigin;
        private Transform _rightHandOrigin;
        private bool _isDriving;

        // ──────────────────────────────────────────────────
        // 생애주기
        // ──────────────────────────────────────────────────

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            _isActive.OnValueChanged += OnActiveChanged;
            ApplyVisible(_isActive.Value);

            TankDriver.OnLocalDriveStarted += OnLocalDriveStarted;
            TankDriver.OnLocalDriveStopped += OnLocalDriveStopped;
        }

        public override void OnNetworkDespawn()
        {
            base.OnNetworkDespawn();

            _isActive.OnValueChanged -= OnActiveChanged;
            TankDriver.OnLocalDriveStarted -= OnLocalDriveStarted;
            TankDriver.OnLocalDriveStopped -= OnLocalDriveStopped;
        }

        // ──────────────────────────────────────────────────
        // 드라이브 이벤트 (로컬 클라이언트에서만 발화)
        // ──────────────────────────────────────────────────

        private void OnLocalDriveStarted()
        {
            _isDriving = true;

            var xrOrigin = FindFirstObjectByType<XROrigin>();
            if (xrOrigin != null)
            {
                _headOrigin      = xrOrigin.Camera.transform;
                _leftHandOrigin  = xrOrigin.transform.Find("Camera Offset/Left Controller");
                _rightHandOrigin = xrOrigin.transform.Find("Camera Offset/Right Controller");
            }

            SetActiveServerRpc(true);
        }

        private void OnLocalDriveStopped()
        {
            _isDriving = false;
            SetActiveServerRpc(false);
        }

        // ──────────────────────────────────────────────────
        // LateUpdate
        // ──────────────────────────────────────────────────

        private void LateUpdate()
        {
            if (_isDriving && _driverCameraPos != null && _driverSeatPos != null)
            {
                // 로컬 운전자: 재매핑 계산 → 서버로 전송
                Quaternion invCamRot = Quaternion.Inverse(_driverCameraPos.rotation);

                var pose = new AvatarPose
                {
                    HeadPos      = _headOrigin      != null ? Remap(_headOrigin.position, invCamRot)      : Vector3.zero,
                    HeadRot      = _headOrigin      != null ? RemapRot(_headOrigin.rotation, invCamRot)   : Quaternion.identity,
                    LeftHandPos  = _leftHandOrigin  != null ? Remap(_leftHandOrigin.position, invCamRot)  : Vector3.zero,
                    LeftHandRot  = _leftHandOrigin  != null ? RemapRot(_leftHandOrigin.rotation, invCamRot) : Quaternion.identity,
                    RightHandPos = _rightHandOrigin != null ? Remap(_rightHandOrigin.position, invCamRot) : Vector3.zero,
                    RightHandRot = _rightHandOrigin != null ? RemapRot(_rightHandOrigin.rotation, invCamRot) : Quaternion.identity,
                };

                UpdatePoseServerRpc(pose);
                return;
            }

            // 원격 클라이언트: NetworkVariable → 아바타 적용
            if (!_isDriving && _isActive.Value)
            {
                var p = _pose.Value;
                if (_head != null)      _head.SetPositionAndRotation(p.HeadPos, p.HeadRot);
                if (_leftHand != null)  _leftHand.SetPositionAndRotation(p.LeftHandPos, p.LeftHandRot);
                if (_rightHand != null) _rightHand.SetPositionAndRotation(p.RightHandPos, p.RightHandRot);
            }
        }

        // ──────────────────────────────────────────────────
        // 헬퍼
        // ──────────────────────────────────────────────────

        private Vector3 Remap(Vector3 worldPos, Quaternion invCamRot)
        {
            Vector3 localOffset = invCamRot * (worldPos - _driverCameraPos.position);
            return _driverSeatPos.position + _driverSeatPos.rotation * localOffset;
        }

        private Quaternion RemapRot(Quaternion worldRot, Quaternion invCamRot)
        {
            return _driverSeatPos.rotation * (invCamRot * worldRot);
        }

        private void OnActiveChanged(bool _, bool active) => ApplyVisible(active);

        /// <summary>
        /// active=true  → 아바타 파츠 활성, 로컬 운전자는 렌더러만 끔.
        ///                 _defaultDriverModel이 있으면 비활성화.
        /// active=false → 파츠 비활성, _defaultDriverModel 복원.
        /// </summary>
        private void ApplyVisible(bool active)
        {
            bool showParts = active && !_isDriving;

            if (_head != null)      _head.gameObject.SetActive(showParts);
            if (_leftHand != null)  _leftHand.gameObject.SetActive(showParts);
            if (_rightHand != null) _rightHand.gameObject.SetActive(showParts);
        }

        // ── RPC ─────────────────────────────────────────────

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SetActiveServerRpc(bool active) => _isActive.Value = active;

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void UpdatePoseServerRpc(AvatarPose pose) => _pose.Value = pose;
    }

    /// <summary>아바타 머리·양손의 위치·회전을 하나의 NetworkVariable로 묶어 전송.</summary>
    public struct AvatarPose : INetworkSerializable
    {
        public Vector3    HeadPos;
        public Quaternion HeadRot;
        public Vector3    LeftHandPos;
        public Quaternion LeftHandRot;
        public Vector3    RightHandPos;
        public Quaternion RightHandRot;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref HeadPos);
            serializer.SerializeValue(ref HeadRot);
            serializer.SerializeValue(ref LeftHandPos);
            serializer.SerializeValue(ref LeftHandRot);
            serializer.SerializeValue(ref RightHandPos);
            serializer.SerializeValue(ref RightHandRot);
        }
    }
}
