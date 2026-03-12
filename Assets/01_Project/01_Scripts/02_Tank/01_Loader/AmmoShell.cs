// ============================================================
// [유니티 설정 방법]
//
// 1. 포탄 프리팹 생성
//    Hierarchy > 3D Object (Capsule / Cylinder 등) 생성
//    → 포탄 모양 메시 또는 임시 도형으로 시작 가능
//
// 2. 프리팹에 컴포넌트 추가
//    Inspector > Add Component > AmmoShell
//    → Rigidbody, XRGrabInteractable이 자동으로 함께 추가됩니다.
//    → Collider (CapsuleCollider 등) 는 직접 추가해야 합니다.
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
// 6. 외부 스크립트에서 호출하는 시점
//    - NotifyLoaded() : XRSocketInteractor의 selectEntered 이벤트에서 호출
//                       또는 장전 트리거 콜라이더의 OnTriggerEnter에서 호출
//    - NotifyFired()  : FireSystem.Fire() 내부에서 호출
//    - CancelLoad()   : 장전 취소 버튼 / 소켓 분리 이벤트에서 호출
// ============================================================

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;

[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(XRGrabInteractable))]
// [RequireComponent] : 필수 컴포넌트를 자동 추가하고, 실수로 삭제하지 못하게 보호합니다.
public class AmmoShell : MonoBehaviour
{
    // [Header] : 인스펙터에서 구분선과 제목을 표시합니다.
    [Header("Ammo Info")]
    // [SerializeField] : private 필드를 인스펙터에서 편집 가능하게 합니다.
    [SerializeField] private AmmoType ammoType = AmmoType.AP;

    [Header("Events")]
    // UnityEvent<T> : 인스펙터에서 리스너를 연결할 수 있는 이벤트입니다.
    // public으로 선언하면 Inspector의 이벤트 슬롯에서 드래그&드롭으로 메서드를 연결할 수 있습니다.
    public UnityEvent<AmmoShell> onLoaded;   // 장전 소켓에 삽입됐을 때
    public UnityEvent<AmmoShell> onFired;    // 발사됐을 때 (FireSystem에서 호출)
    public UnityEvent<AmmoShell> onDropped;  // 바닥에 떨어졌을 때

    // 프로퍼티 : 외부에서는 읽기만 가능(get), 내부에서만 쓰기 가능(private set)
    public AmmoType AmmoType => ammoType;
    public bool IsGrabbed { get; private set; }    // 현재 손에 들려있는지
    public bool IsLoaded { get; private set; }     // 장전 완료 상태인지
    public XRGrabInteractable GrabInteractable { get; private set; }  // AmmoRack에서 접근용

    private Rigidbody _rb;

    // Awake() : 씬 로드 직후 실행 — 컴포넌트 참조와 이벤트 등록을 합니다.
    private void Awake()
    {
        // GetComponent<T>() : 같은 GameObject에 붙은 컴포넌트를 가져옵니다.
        GrabInteractable = GetComponent<XRGrabInteractable>();
        _rb = GetComponent<Rigidbody>();

        // selectEntered : 손이 포탄을 잡는 순간 발동하는 XRI 이벤트
        // 람다식(_ => ...) : 이벤트 인자가 필요 없을 때 _ 로 무시합니다.
        GrabInteractable.selectEntered.AddListener(_ => IsGrabbed = true);

        // selectExited : 손에서 포탄을 놓는 순간 발동하는 XRI 이벤트
        GrabInteractable.selectExited.AddListener(OnReleased);
    }

    // SelectExitEventArgs : 어떤 손(Interactor)이 놓았는지 정보를 담은 이벤트 인자
    private void OnReleased(SelectExitEventArgs args)
    {
        IsGrabbed = false;

        // 장전되지 않은 상태에서 놓으면 Drop 이벤트 발동
        // Invoke() : UnityEvent에 등록된 모든 리스너를 호출합니다.
        if (!IsLoaded)
            onDropped.Invoke(this);
    }

    /// <summary>
    /// 장전 완료 처리 — LoadSocket 또는 장전 트리거에서 호출합니다.
    /// </summary>
    public void NotifyLoaded()
    {
        if (IsLoaded) return;  // 중복 호출 방지
        IsLoaded = true;
        // XRGrabInteractable.enabled = false : 이 포탄을 더 이상 Grab할 수 없게 잠급니다.
        // 장전된 포탄을 실수로 다시 집는 것을 방지합니다.
        GrabInteractable.enabled = false;
        onLoaded.Invoke(this);
    }

    /// <summary>
    /// 발사 처리 — FireSystem.Fire()에서 호출합니다.
    /// </summary>
    public void NotifyFired()
    {
        onFired.Invoke(this);
        // Destroy(gameObject, delay) : delay초 후 이 오브젝트를 씬에서 제거합니다.
        // 즉시 제거하지 않는 이유 : 발사 VFX / SFX가 재생될 시간을 줍니다.
        Destroy(gameObject, 5f);
    }

    /// <summary>
    /// 장전 취소 — 소켓 분리 또는 취소 버튼에서 호출합니다.
    /// </summary>
    public void CancelLoad()
    {
        if (!IsLoaded) return;
        IsLoaded = false;
        // enabled = true : 다시 Grab 가능 상태로 복구합니다.
        GrabInteractable.enabled = true;
    }
}

// enum : 관련된 상수 값들을 이름으로 묶어 가독성을 높입니다.
// 인스펙터에서 드롭다운으로 선택할 수 있습니다.
public enum AmmoType
{
    AP,   // 철갑탄  — Armor Piercing
    HE,   // 고폭탄  — High Explosive
    HEAT, // 성형작약탄 — High Explosive Anti-Tank
}
