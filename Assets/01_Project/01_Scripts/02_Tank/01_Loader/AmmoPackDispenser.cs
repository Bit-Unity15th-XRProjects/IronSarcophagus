// ============================================================
// [유니티 설정 방법]
//
// 1. AmmoBox 오브젝트 (포탄 상자 메시) 선택
//    Inspector > Add Component > AmmoRack
//    → NetworkObject, XRGrabInteractable이 자동으로 함께 추가됩니다.
//
// 2. AmmoRack 컴포넌트 인스펙터 설정
//    ┌─ Shell ──────────────────────────────────────────────┐
//    │  Shell Prefab      : AmmoShell이 붙은 포탄 프리팹    │
//    │                      ※ NetworkManager > Network     │
//    │                        Prefabs에 반드시 등록할 것   │
//    │  Shell Spawn Point : 랙 안쪽 빈 GameObject Transform │
//    │                      (포탄이 나타날 위치/방향)       │
//    ├─ Refill ─────────────────────────────────────────────┤
//    │  Refill Delay  : 다음 포탄 준비까지 대기 시간(초)    │
//    │  Infinite Ammo : true → 무한 보충 / false → 유한     │
//    ├─ State Feedback (선택) ──────────────────────────────┤
//    │  Ready Indicator : 상태 표시용 Renderer (LED 등)     │
//    │  Ready Color     : 준비 완료 색상 (기본 초록)        │
//    │  Empty Color     : 보충 중 색상 (기본 빨강)          │
//    └──────────────────────────────────────────────────────┘
//
// 3. XRGrabInteractable 설정 (자동 설정되지만 확인 권장)
//    - Movement Type : Instantaneous 권장
//    ※ trackPosition / trackRotation / throwOnDetach 는
//      Awake()에서 자동으로 false 처리됩니다 (랙 고정).
//
// 4. 씬에 포탄을 미리 배치하고 싶은 경우
//    AmmoBox 오브젝트의 자식으로 AmmoShell 프리팹 배치
//    → Start()에서 자동 수집하여 우선 사용합니다.
//    ※ 미리 배치된 포탄도 NetworkObject 컴포넌트가 있어야 합니다.
//
// 5. NGO 필수 조건
//    - 씬에 NetworkManager가 반드시 있어야 합니다.
//    - 씬에 XRInteractionManager가 반드시 있어야 합니다.
// ============================================================

using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable))]
public class AmmoPackDispenser : NetworkBehaviour
{
    [Header("Shell")]
    [SerializeField] private GameObject _shellPrefab;
    [SerializeField] private Transform _shellSpawnPoint;

    [Header("Refill")]
    [SerializeField] private float _refillDelay = 3f;
    [SerializeField] private bool _infiniteAmmo = true;

    [Header("State Feedback (Optional)")]
    [SerializeField] private Renderer _readyIndicator;
    [SerializeField] private Color _readyColor = Color.green;
    [SerializeField] private Color _emptyColor = Color.red;

    private UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable _rackInteractable;
    private XRInteractionManager _interactionManager;
    private readonly List<AmmoPack> _preloadedShells = new();

    // NetworkVariable : 모든 클라이언트가 준비 상태(LED)를 동기화합니다.
    private readonly NetworkVariable<bool> _netIsReady = new(true,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // ServerRpc 요청과 ClientRpc 응답 사이에 잡은 Interactor를 임시 보관합니다.
    private UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor _pendingInteractor;

    public bool IsReady => _netIsReady.Value;

    private void Awake()
    {
        // AmmoPack과 동일한 이유로 NGO 부모 계층 검사 비활성화
        GetComponent<NetworkObject>().AutoObjectParentSync = false;

        _rackInteractable = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();

        // 랙 자체는 고정 오브젝트 — 손을 따라 움직이지 않도록 설정
        _rackInteractable.trackPosition = false;
        _rackInteractable.trackRotation = false;
        _rackInteractable.throwOnDetach = false;

        _rackInteractable.selectEntered.AddListener(OnDispenserGrabbed);
    }

    private void Start()
    {
        GetComponentsInChildren(true, _preloadedShells);

        _interactionManager = _rackInteractable.interactionManager
                              ?? FindObjectOfType<XRInteractionManager>();
    }

    // OnNetworkSpawn() : 네트워크 등록 직후 NetworkVariable을 구독합니다.
    public override void OnNetworkSpawn()
    {
        _netIsReady.OnValueChanged += OnReadyStateChanged;
        SetIndicator(_netIsReady.Value);
    }

    public override void OnNetworkDespawn()
    {
        _netIsReady.OnValueChanged -= OnReadyStateChanged;
    }

    private void OnReadyStateChanged(bool prev, bool current)
    {
        SetIndicator(current);
    }

    private void OnDispenserGrabbed(SelectEnterEventArgs args)
    {
        Debug.Log($"[AmmoDispenser] OnDispenserGrabbed: IsReady={_netIsReady.Value}, interactor={args.interactorObject}");

        if (!_netIsReady.Value)
        {
            Debug.LogWarning("[AmmoDispenser] OnDispenserGrabbed: 준비 안 됨 — 랙 Grab 해제");
            StartCoroutine(ReleaseNextFrame(args.interactorObject));
            return;
        }

        _pendingInteractor = args.interactorObject;
        RequestPackRpc();
        Debug.Log("[AmmoDispenser] RequestPackRpc 호출");
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestPackRpc(RpcParams rpcParams = default)
    {
        ulong senderId = rpcParams.Receive.SenderClientId;

        AmmoPack shell = GetOrSpawnPack();
        if (shell == null)
        {
            // 포탄 없음 — 요청한 클라이언트에게만 실패를 알립니다.
            ReceivePackRpc(ulong.MaxValue, RpcTarget.Single(senderId, RpcTargetUse.Temp));
            return;
        }

        if (_infiniteAmmo)
            StartCoroutine(Refill());
        else
            _netIsReady.Value = false;

        // 생성된 포탄의 NetworkObjectId를 요청 클라이언트에게만 전달합니다.
        ReceivePackRpc(shell.NetworkObject.NetworkObjectId, RpcTarget.Single(senderId, RpcTargetUse.Temp));
    }

    // SendTo.SpecifiedInParams : 호출 시 지정한 특정 클라이언트에게만 전달됩니다.
    [Rpc(SendTo.SpecifiedInParams)]
    private void ReceivePackRpc(ulong shellNetworkObjectId, RpcParams rpcParams = default)
    {
        var interactor = _pendingInteractor;
        _pendingInteractor = null;

        Debug.Log($"[AmmoDispenser] ReceivePackRpc: shellId={shellNetworkObjectId}");

        if (shellNetworkObjectId == ulong.MaxValue)
        {
            Debug.LogWarning("[AmmoDispenser] ReceivePackRpc: 포탄 없음 — 랙 Grab 해제");
            StartCoroutine(ReleaseNextFrame(interactor));
            return;
        }

        StartCoroutine(WaitForSpawnAndTransfer(shellNetworkObjectId, interactor));
    }

    // 스폰 메시지가 RPC보다 늦게 처리되는 경우를 대비해 최대 _spawnWaitFrames 프레임 대기 후 재시도합니다.
    private const int k_spawnWaitFrames = 10;

    private IEnumerator WaitForSpawnAndTransfer(
        ulong shellNetworkObjectId,
        UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor interactor)
    {
        int waited = 0;
        NetworkObject shellNetObj = null;

        while (waited < k_spawnWaitFrames)
        {
            if (NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(shellNetworkObjectId, out shellNetObj))
            {
                Debug.Log($"[AmmoDispenser] 스폰 오브젝트 발견 (waited={waited}프레임)");
                break;
            }
            waited++;
            Debug.Log($"[AmmoDispenser] 스폰 대기 중... ({waited}/{k_spawnWaitFrames})");
            yield return null;
        }

        if (shellNetObj == null)
        {
            Debug.LogWarning($"[AmmoDispenser] WaitForSpawnAndTransfer: {k_spawnWaitFrames}프레임 내 스폰 오브젝트 미발견 — 랙 Grab 해제");
            StartCoroutine(ReleaseNextFrame(interactor));
            yield break;
        }

        AmmoPack shell = shellNetObj.GetComponent<AmmoPack>();
        if (shell == null)
        {
            Debug.LogWarning("[AmmoDispenser] WaitForSpawnAndTransfer: AmmoPack 컴포넌트 없음 — 랙 Grab 해제");
            StartCoroutine(ReleaseNextFrame(interactor));
            yield break;
        }

        Debug.Log("[AmmoDispenser] TransferGrab 시작");
        StartCoroutine(TransferGrab(interactor, shell));
    }

    /// <summary>미리 배치된 포탄 → 없으면 프리팹 생성 (서버 전용)</summary>
    private AmmoPack GetOrSpawnPack()
    {
        // 씬에 배치된 포탄 우선 (뒤에서부터 순회하여 RemoveAt 비용 절감)
        for (int i = _preloadedShells.Count - 1; i >= 0; i--)
        {
            var s = _preloadedShells[i];
            if (s != null && !s.IsGrabbed)
            {
                _preloadedShells.RemoveAt(i);
                // SetParent(null) : 랙의 자식 계층에서 분리하여 독립 오브젝트로 만듭니다.
                // NetworkTransform이 있으면 서버 → 클라이언트로 위치가 자동 동기화됩니다.
                s.transform.SetParent(null);
                return s;
            }
        }

        if (_shellPrefab == null)
        {
            Debug.LogWarning($"[AmmoRack] _shellPrefab이 설정되지 않았습니다. ({name})", this);
            return null;
        }

        if (_shellPrefab.GetComponent<NetworkObject>() == null)
        {
            Debug.LogError($"[AmmoRack] _shellPrefab에 NetworkObject 컴포넌트가 없습니다.", this);
            return null;
        }

        Vector3 pos = _shellSpawnPoint != null ? _shellSpawnPoint.position : transform.position;
        Quaternion rot = _shellSpawnPoint != null ? _shellSpawnPoint.rotation : transform.rotation;

        var go = Instantiate(_shellPrefab, pos, rot);
        // NetworkObject.Spawn(true) : 네트워크에 등록하고, 씬 언로드 시 함께 파괴합니다.
        //                             Instantiate 후 반드시 서버에서 Spawn()을 호출해야
        //                             모든 클라이언트에 오브젝트가 나타납니다.
        go.GetComponent<NetworkObject>().Spawn(true);
        return go.GetComponent<AmmoPack>();
    }

    /// <summary>랙 Grab 해제 후 포탄 Grab 이전 (한 프레임 대기)</summary>
    private IEnumerator TransferGrab(
        UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor interactor,
        AmmoPack shell)
    {
        // 이벤트 콜백 도중 SelectExit를 바로 호출하면 XRI 내부 스택이 충돌하므로 한 프레임 뒤로 미룹니다.
        yield return null;

        if (_interactionManager == null)
        {
            Debug.LogError("[AmmoDispenser] TransferGrab: _interactionManager가 null — XRInteractionManager를 찾지 못함");
            yield break;
        }

        Debug.Log($"[AmmoDispenser] TransferGrab: SelectExit 랙, SelectEnter 포탄({shell.name})");
        _interactionManager.SelectExit(interactor, _rackInteractable);

        var shellGrab = shell.GrabInteractable;
        if (shellGrab != null)
            _interactionManager.SelectEnter(interactor, shellGrab);
        else
            Debug.LogWarning("[AmmoDispenser] TransferGrab: shell.GrabInteractable이 null — 포탄 Grab 전달 실패");
    }

    private IEnumerator Refill()
    {
        _netIsReady.Value = false;
        yield return new WaitForSeconds(_refillDelay);
        _netIsReady.Value = true;
    }

    private IEnumerator ReleaseNextFrame(
        UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor interactor)
    {
        yield return null;
        _interactionManager.SelectExit(interactor, _rackInteractable);
    }

    private void SetIndicator(bool ready)
    {
        if (_readyIndicator == null) return;
        _readyIndicator.material.color = ready ? _readyColor : _emptyColor;
    }

    private void OnDestroy()
    {
        if (_rackInteractable != null)
            _rackInteractable.selectEntered.RemoveListener(OnDispenserGrabbed);
    }
}
