// ============================================================
// [유니티 설정 방법]
//
// 1. AmmoBox 오브젝트 (포탄 상자 메시) 선택
//    Inspector > Add Component > AmmoRack
//    → XRGrabInteractable이 자동으로 함께 추가됩니다.
//
// 2. AmmoRack 컴포넌트 인스펙터 설정
//    ┌─ Shell ──────────────────────────────────────────────┐
//    │  Shell Prefab      : AmmoShell이 붙은 포탄 프리팹    │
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
//    - Interaction Layer Mask : 손 레이어와 일치시킬 것
//    ※ trackPosition / trackRotation / throwOnDetach 는
//      Awake()에서 자동으로 false 처리됩니다 (랙 고정).
//
// 4. 씬에 포탄을 미리 배치하고 싶은 경우
//    AmmoBox 오브젝트의 자식으로 AmmoShell 프리팹 배치
//    → Start()에서 자동 수집하여 우선 사용합니다.
//    → 미리 배치된 포탄이 모두 소진되면 shellPrefab으로 생성.
//
// 5. XR Interaction Manager
//    씬에 XRInteractionManager 오브젝트가 반드시 있어야 합니다.
//    (XR Origin 프리팹 배치 시 자동 생성됨)
// ============================================================

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

[RequireComponent(typeof(UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable))]
// [RequireComponent] : 이 컴포넌트 추가 시 XRGrabInteractable을 자동으로 함께 추가합니다.
public class AmmoRack : MonoBehaviour
{
    // [Header] : 인스펙터에서 필드를 그룹으로 나눠 표시합니다.
    [Header("Shell")]
    // [SerializeField] : private이지만 인스펙터에서 편집 가능하게 합니다.
    [SerializeField] private GameObject shellPrefab;       // 생성할 포탄 프리팹
    [SerializeField] private Transform shellSpawnPoint;    // 포탄 생성 위치/방향 기준점

    [Header("Refill")]
    [SerializeField] private float refillDelay = 3f;       // 포탄 보충 대기 시간(초)
    [SerializeField] private bool infiniteAmmo = true;     // 무한 탄약 여부

    [Header("State Feedback (Optional)")]
    [SerializeField] private Renderer readyIndicator;      // 준비 상태 표시 Renderer (없어도 됨)
    [SerializeField] private Color readyColor = Color.green;
    [SerializeField] private Color emptyColor = Color.red;

    private UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable _rackInteractable;
    private XRInteractionManager _interactionManager;
    private readonly List<AmmoShell> _preloadedShells = new();
    private bool _isReady = true;

    public bool IsReady => _isReady;

    // Awake() : 씬 로드 직후, Start()보다 먼저 실행됩니다.
    //           컴포넌트 참조 초기화와 이벤트 등록에 사용합니다.
    private void Awake()
    {
        // GetComponent<T>() : 같은 오브젝트에 붙은 컴포넌트를 가져옵니다.
        _rackInteractable = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();

        // 랙 자체는 고정 오브젝트 — 손을 따라 움직이지 않도록 설정
        _rackInteractable.trackPosition = false;   // 손 위치를 따라가지 않음
        _rackInteractable.trackRotation = false;   // 손 회전을 따라가지 않음
        _rackInteractable.throwOnDetach = false;   // 놓을 때 물리 던지기 비활성화

        // selectEntered : XRGrabInteractable의 UnityEvent — 잡는 순간 발동
        // AddListener() : 이벤트 발생 시 호출할 메서드를 등록합니다.
        _rackInteractable.selectEntered.AddListener(OnRackGrabbed);
    }

    // Start() : 첫 번째 Update() 직전에 한 번 실행됩니다.
    //           다른 오브젝트에 의존하는 초기화는 Awake 대신 여기서 합니다.
    private void Start()
    {
        // GetComponentsInChildren<T>(bool includeInactive, List<T> result)
        // : 자신과 모든 자식 오브젝트에서 T 컴포넌트를 수집합니다.
        //   true 전달 시 비활성화된 자식도 포함합니다.
        GetComponentsInChildren(true, _preloadedShells);
        SetIndicator(_isReady);

        // XRGrabInteractable.interactionManager : 씬의 XRInteractionManager 참조
        // null 병합 연산자(??) : 왼쪽이 null이면 오른쪽을 사용합니다.
        // FindObjectOfType<T>() : 씬 전체에서 T 타입 컴포넌트를 검색합니다 (느리므로 Start에서만 사용).
        _interactionManager = _rackInteractable.interactionManager
                              ?? FindObjectOfType<XRInteractionManager>();
    }

    // SelectEnterEventArgs : 잡은 손(Interactor) 정보를 담은 이벤트 인자
    private void OnRackGrabbed(SelectEnterEventArgs args)
    {
        if (!_isReady)
        {
            // 보충 중일 때 잡으면 즉시 해제 (한 프레임 후 처리 — 이벤트 스택 충돌 방지)
            // StartCoroutine() : IEnumerator 메서드를 비동기적으로 실행합니다.
            StartCoroutine(ReleaseNextFrame(args.interactorObject));
            return;
        }

        AmmoShell shell = GetOrSpawnShell();
        if (shell == null)
        {
            StartCoroutine(ReleaseNextFrame(args.interactorObject));
            return;
        }

        // Grab 이전(Transfer) 코루틴 시작
        StartCoroutine(TransferGrab(args.interactorObject, shell));
    }

    /// <summary>미리 배치된 포탄 → 없으면 프리팹 생성</summary>
    private AmmoShell GetOrSpawnShell()
    {
        // 1) 씬에 배치된 포탄 우선 (뒤에서부터 순회하여 RemoveAt 비용 절감)
        for (int i = _preloadedShells.Count - 1; i >= 0; i--)
        {
            var s = _preloadedShells[i];
            if (s != null && !s.IsGrabbed)
            {
                _preloadedShells.RemoveAt(i);
                // SetParent(null) : 랙의 자식 계층에서 분리하여 독립 오브젝트로 만듭니다.
                s.transform.SetParent(null);
                return s;
            }
        }

        // 2) 프리팹으로 새로 생성
        if (shellPrefab == null)
        {
            // Debug.LogWarning() : 노란색 경고 메시지 — 게임은 계속 실행됩니다.
            // 두 번째 인자(this) : Console에서 클릭 시 해당 오브젝트를 하이라이트합니다.
            Debug.LogWarning($"[AmmoRack] shellPrefab이 설정되지 않았습니다. ({name})", this);
            return null;
        }

        // shellSpawnPoint가 없으면 이 오브젝트의 위치/방향을 기본값으로 사용
        Vector3 pos = shellSpawnPoint != null ? shellSpawnPoint.position : transform.position;
        Quaternion rot = shellSpawnPoint != null ? shellSpawnPoint.rotation : transform.rotation;

        // Instantiate() : 프리팹을 씬에 생성합니다. (위치, 회전 지정)
        var go = Instantiate(shellPrefab, pos, rot);
        return go.GetComponent<AmmoShell>();
    }

    /// <summary>랙 Grab 해제 후 포탄 Grab 이전 (한 프레임 대기)</summary>
    private IEnumerator TransferGrab(UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor interactor, AmmoShell shell)
    {
        // yield return null : 다음 프레임까지 대기합니다.
        // 이벤트 콜백 도중 SelectExit를 바로 호출하면 XRI 내부 스택이 충돌하므로 한 프레임 뒤로 미룹니다.
        yield return null;

        // SelectExit() : 지정 Interactor가 이 Interactable을 강제로 놓게 합니다.
        _interactionManager.SelectExit(interactor, _rackInteractable);

        // SelectEnter() : 지정 Interactor가 포탄을 강제로 잡게 합니다.
        var shellGrab = shell.GrabInteractable;
        if (shellGrab != null)
            _interactionManager.SelectEnter(interactor, shellGrab);

        // 무한 탄약이면 Refill 코루틴으로 보충 대기 / 유한이면 바로 잠금
        if (infiniteAmmo)
            StartCoroutine(Refill());
        else
        {
            _isReady = false;
            SetIndicator(false);
        }
    }

    // IEnumerator : 코루틴 메서드 반환 타입 — yield 키워드로 실행을 중단·재개합니다.
    private IEnumerator Refill()
    {
        _isReady = false;
        SetIndicator(false);
        // WaitForSeconds() : 지정한 초(실제 게임 시간)만큼 대기 후 재개합니다.
        yield return new WaitForSeconds(refillDelay);
        _isReady = true;
        SetIndicator(true);
    }

    private IEnumerator ReleaseNextFrame(UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor interactor)
    {
        yield return null;
        _interactionManager.SelectExit(interactor, _rackInteractable);
    }

    private void SetIndicator(bool ready)
    {
        if (readyIndicator == null) return;
        // Renderer.material : 이 Renderer 전용 복사본 Material을 반환합니다.
        // (공유 Material을 수정하면 같은 Material을 쓰는 모든 오브젝트에 영향이 가므로 주의)
        readyIndicator.material.color = ready ? readyColor : emptyColor;
    }

    // OnDestroy() : 오브젝트가 파괴될 때 호출됩니다.
    //               AddListener로 등록한 이벤트는 반드시 RemoveListener로 해제해야 메모리 누수를 방지합니다.
    private void OnDestroy()
    {
        if (_rackInteractable != null)
            _rackInteractable.selectEntered.RemoveListener(OnRackGrabbed);
    }
}
