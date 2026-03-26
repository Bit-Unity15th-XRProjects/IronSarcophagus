// ============================================================
// [유니티 설정 방법]
//
// 1. 포탄 프리팹 생성
//    Hierarchy > 3D Object (Capsule / Cylinder 등) 생성
//    → 포탄 모양 메시 또는 임시 도형으로 시작 가능
//
// 2. 프리팹에 컴포넌트 추가
//    Inspector > Add Component > AmmoShell
//    → Rigidbody, NetworkObject, XRGrabInteractable이 자동으로 함께 추가됩니다.
//    → Collider (CapsuleCollider 등) 는 직접 추가해야 합니다.
//    ※ NGO: shellPrefab은 반드시 NetworkManager의 Network Prefabs 목록에 등록해야 합니다.
//
// 3. AmmoShell 컴포넌트 인스펙터 설정
//    ┌─ Ammo Info ──────────────────────────────────────────┐
//    │  Ammo Type : AP(철갑탄) / HE(고폭탄) / HEAT(성형작약탄) │
//    ├─ Events (선택, Inspector에서 연결) ─────────────────┤
//    │  On Loaded  : 장전 소켓 삽입 시 호출 (예: 장전 애니) │
//    │  On Fired   : 발사 후 호출 (예: VFX 재생)           │
//    │  On Dropped : 바닥에 떨어졌을 때 (예: SFX)          │
//    └──────────────────────────────────────────────────────┘
//
// 4. XRGrabInteractable 설정 권장값
//    - Movement Type    : Velocity Tracking (물리 기반, 자연스러운 그랩)
//    - Attach Transform : 포탄 중앙 기준점 빈 GameObject 연결 (잡는 위치 보정)
//    - Throw On Detach  : true (놓을 때 물리 던지기 활성화)
//
// 5. Rigidbody 설정 권장값
//    - Mass              : 5 ~ 10 (포탄 무게감)
//    - Use Gravity       : true
//    - Collision Detection : Continuous (빠른 오브젝트 충돌 누락 방지)
//
// 6. 외부 스크립트에서 호출하는 시점 (서버에서만 호출)
//    - NotifyLoaded() : XRSocketInteractor의 selectEntered 이벤트에서 호출
//    - NotifyFired()  : FireSystem.Fire() 내부에서 호출
//    - CancelLoad()   : 장전 취소 버튼 / 소켓 분리 이벤트에서 호출
// ============================================================

using System;
using System.Collections;
using IronSarcophagus.Core;
using IronSarcophagus.Tank;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;

[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable))]
public class AmmoPack : NetworkBehaviour
{
    [Header("Ammo Info")]
    [SerializeField] private AmmoData _ammoData;
    [SerializeField] private int _totalRounds = 20;     // 탄 박스 초기 발수 (프리팹별 설정)

    [Header("Events")]
    public UnityEvent<AmmoPack> onLoaded;
    public UnityEvent<AmmoPack> onFired;
    public UnityEvent<AmmoPack> onDropped;

    // NetworkVariable : 서버에서만 쓰고, 모든 클라이언트가 읽을 수 있습니다.
    //                   값이 바뀌면 OnValueChanged 이벤트로 모든 클라이언트에 자동 전파됩니다.
    private readonly NetworkVariable<bool> _netIsGrabbed = new(false,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<bool> _netIsLoaded = new(false,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<int> _netCurrentRounds = new(0,
        NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    /// <summary>잔탄 변경 시 발생. (currentRounds, totalRounds) — BarrelLoader를 통해 HUD로 전달됩니다.</summary>
    public event Action<int, int> OnRoundsChanged;

    public AmmoData AmmoData       => _ammoData;
    public int      TotalRounds    => _totalRounds;
    public int      CurrentRounds  => _netCurrentRounds.Value;
    public bool     IsEmpty        => _netCurrentRounds.Value <= 0;
    public bool     IsGrabbed      => _netIsGrabbed.Value;
    public bool     IsLoaded       => _netIsLoaded.Value;
    public UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable GrabInteractable { get; private set; }

    // Awake() : NetworkBehaviour에서도 동일하게 컴포넌트 참조 초기화에 사용합니다.
    private void Awake()
    {
        // XRI가 grab/release 시 transform.SetParent를 호출하는데,
        // 부모가 NetworkObject가 아니면 NGO가 InvalidParentException을 던집니다.
        // AutoObjectParentSync = false 로 NGO의 부모 계층 검사를 비활성화합니다.
        // (위치 동기화는 NetworkTransform이 담당하므로 gameplay에는 영향 없음)
        GetComponent<NetworkObject>().AutoObjectParentSync = false;

        GrabInteractable = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();

        // XRI 이벤트는 로컬에서 발생 — 상태 변경은 Rpc를 통해 서버로 전달합니다.
        // IsSpawned 체크: NetworkObject Spawn 전에 XR Grab이 발생하면 RPC 호출이 실패합니다.
        GrabInteractable.selectEntered.AddListener(_ => { if (IsSpawned) SetGrabbedRpc(true); });
        GrabInteractable.selectExited.AddListener(args => { if (IsSpawned) OnReleased(args); });
    }

    // OnNetworkSpawn() : 오브젝트가 네트워크에 등록된 직후 호출됩니다.
    //                    NetworkVariable 구독은 여기서 해야 초기값 콜백을 놓치지 않습니다.
    public override void OnNetworkSpawn()
    {
        // 서버에서 초기 잔탄 설정
        if (IsServer)
            _netCurrentRounds.Value = _totalRounds;

        _netCurrentRounds.OnValueChanged += OnRoundsValueChanged;
    }

    // OnNetworkDespawn() : 네트워크에서 해제될 때 구독을 정리합니다.
    public override void OnNetworkDespawn()
    {
        _netCurrentRounds.OnValueChanged -= OnRoundsValueChanged;
        OnRoundsChanged = null; // Despawn이 selectExited보다 먼저 오는 경우 BarrelLoader 구독 누락 방지
    }

    private void OnRoundsValueChanged(int _, int current)
    {
        OnRoundsChanged?.Invoke(current, _totalRounds);
    }

    private void OnReleased(SelectExitEventArgs args)
    {
        SetGrabbedRpc(false);

        // 장전되지 않은 채 놓이면 Drop 이벤트 발동 (로컬 피드백)
        if (!IsLoaded)
            onDropped.Invoke(this);
    }

    // [Rpc(SendTo.Server)] : 클라이언트가 서버로 호출하는 RPC입니다.
    // RpcInvokePermission.Everyone : 소유자가 아닌 클라이언트도 호출 가능합니다.
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void SetGrabbedRpc(bool grabbed)
    {
        _netIsGrabbed.Value = grabbed;
    }

    /// <summary>장전 완료 처리 — 서버에서만 호출합니다.</summary>
    public void NotifyLoaded()
    {
        if (!IsServer || _netIsLoaded.Value) return;
        _netIsLoaded.Value = true;      // NetworkVariable → 모든 클라이언트에 자동 전파
        FireLoadedEventRpc();
    }

    // [Rpc(SendTo.ClientsAndHost)] : 서버에서 호출하면 모든 클라이언트(호스트 포함)에서 실행됩니다.
    [Rpc(SendTo.ClientsAndHost)]
    private void FireLoadedEventRpc()
    {
        onLoaded.Invoke(this);
    }

    /// <summary>발사 1발 처리 — 서버에서만 호출합니다. 잔탄 소진 시 자동 Despawn.</summary>
    public void NotifyFired()
    {
        if (!IsServer) return;

        _netCurrentRounds.Value = Mathf.Max(0, _netCurrentRounds.Value - 1);
        FireFiredEventRpc();

        if (_netCurrentRounds.Value <= 0)
            StartCoroutine(DespawnAfterDelay(GameConst.Ammo.EmptyBoxDespawnDelay));
    }

    [Rpc(SendTo.ClientsAndHost)]
    private void FireFiredEventRpc()
    {
        onFired.Invoke(this);
    }

    private IEnumerator DespawnAfterDelay(float delay)
    {
        yield return new WaitForSeconds(delay);
        // NetworkObject.Despawn(true) : 네트워크에서 해제하고 오브젝트를 파괴합니다.
        //                               Destroy(gameObject) 대신 이것을 사용해야 합니다.
        if (NetworkObject.IsSpawned)
            NetworkObject.Despawn(true);
    }

    /// <summary>장전 취소 — 서버에서만 호출합니다.</summary>
    public void CancelLoad()
    {
        if (!IsServer || !_netIsLoaded.Value) return;
        _netIsLoaded.Value = false;
    }
}
