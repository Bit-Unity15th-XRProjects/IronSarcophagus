using System;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace IronSarcophagus.Network
{
    public class XRINetworkPlayer : NetworkBehaviour
    {
        // ─────────────────────────────────────────
        // 로컬 플레이어 싱글턴
        // ─────────────────────────────────────────
        public static XRINetworkPlayer LocalPlayer;

        // ─────────────────────────────────────────
        // 아바타 트랜스폼
        // ─────────────────────────────────────────
        [Header("아바타 트랜스폼")]
        [SerializeField] Transform _head;
        [SerializeField] Transform _leftHand;
        [SerializeField] Transform _rightHand;

        [Header("로컬 플레이어에서 숨길 손 메시 (1인칭 시점)")]
        [SerializeField] GameObject[] _handObjects;

        // ─────────────────────────────────────────
        // 직업별 모자
        // ─────────────────────────────────────────
        [Serializable]
        public struct RoleHat
        {
            public RoleSync.StationRole role;
            public GameObject hat;
        }

        [Header("직업별 모자 (RoleSync.StationRole → Hat GameObject)")]
        [SerializeField] RoleHat[] _roleHats;

        // ─────────────────────────────────────────
        // 로컬 트래킹 오리진 (런타임 전용)
        // ─────────────────────────────────────────
        XROrigin _xrOrigin;
        Transform _headOrigin;
        Transform _leftHandOrigin;
        Transform _rightHandOrigin;

        // ─────────────────────────────────────────
        // TODO: 음성 채팅
        // 아래 기능들은 Vivox 또는 대체 라이브러리 도입 시 구현
        //
        // - SetVoiceId(string voiceId)         : 플레이어 음성 ID 등록
        // - ToggleSquelch()                    : 로컬에서 특정 플레이어 음소거
        // - positionalVoiceChat                : 3D 위치 기반 공간 음성
        // - playerVoiceAmp (float)             : 음성 진폭 → 입 모션 등 UI 연동
        // - selfMuted (NetworkVariable<bool>)  : 자기 자신 뮤트 상태 네트워크 동기화
        // ─────────────────────────────────────────

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            Debug.Log($"[XRINetworkPlayer] OnNetworkSpawn — clientId={OwnerClientId} IsLocalPlayer={IsLocalPlayer} IsOwner={IsOwner}");

            if (IsLocalPlayer)
            {
                LocalPlayer = this;

                _xrOrigin = FindFirstObjectByType<XROrigin>();
                if (_xrOrigin != null)
                {
                    _headOrigin      = _xrOrigin.Camera.transform;
                    _leftHandOrigin  = _xrOrigin.transform.Find("Camera Offset/Left Controller");
                    _rightHandOrigin = _xrOrigin.transform.Find("Camera Offset/Right Controller");

                    Debug.Log($"[XRINetworkPlayer] 트래킹 설정 완료 — head={_headOrigin != null} L={_leftHandOrigin != null} R={_rightHandOrigin != null}");
                }
                else
                {
                    Debug.LogWarning("[XRINetworkPlayer] XROrigin을 찾을 수 없습니다.");
                }

                // 로컬 플레이어는 아바타 손 메시를 숨긴다 (1인칭 시점에서 이중 렌더링 방지)
                foreach (var hand in _handObjects)
                    hand.SetActive(false);
            }

            // 역할 배정 전: 모든 모자 비활성화
            SetRoleHat(RoleSync.StationRole.None);
        }

        /// <summary>
        /// 컨트롤러 ↔ 핸드트래킹 전환 시 외부(XRHandPoseReplicator 등)에서 호출.
        /// </summary>
        public void SetHandOrigins(Transform left, Transform right)
        {
            _leftHandOrigin  = left;
            _rightHandOrigin = right;
        }

        /// <summary>
        /// 역할에 해당하는 모자만 활성화한다. None이면 전부 비활성화.
        /// RoleSync에서 역할 배정 후 호출할 것.
        /// </summary>
        public void SetRoleHat(RoleSync.StationRole role)
        {
            foreach (var entry in _roleHats)
            {
                if (entry.hat != null)
                    entry.hat.SetActive(entry.role == role);
            }
        }

        // LateUpdate: 애니메이션·물리 연산 이후에 트래킹 위치를 덮어써야 정확하다
        void LateUpdate()
        {
            if (!IsLocalPlayer) return;

            if (_headOrigin != null)
                _head.SetPositionAndRotation(_headOrigin.position, _headOrigin.rotation);

            if (_leftHandOrigin != null)
                _leftHand.SetPositionAndRotation(_leftHandOrigin.position, _leftHandOrigin.rotation);

            if (_rightHandOrigin != null)
                _rightHand.SetPositionAndRotation(_rightHandOrigin.position, _rightHandOrigin.rotation);
        }
    }
}
