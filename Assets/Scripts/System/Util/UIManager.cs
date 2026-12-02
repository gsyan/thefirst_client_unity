//------------------------------------------------------------------------------
using TMPro;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public enum EPopupLayer
{
    Normal  = 0,  // 일반 팝업 (Confirm, Levelup, Formation 등)
    Overlay = 1,  // 오버레이 팝업 (Alert, 에러 알림 - Normal 위에 렌더)
    Count   = 2
}

public class UIManager : MonoSingleton<UIManager>
{
    #region MonoSingleton ---------------------------------------------------------------
    protected override bool ShouldDontDestroyOnLoad => false;

    protected override void OnInitialize()
    {

    }
    #endregion MonoSingleton ---------------------------------------------------------------

    [Header("Animation Settings")]
    protected bool useAnimation = true;
    protected float animationDuration = 0.3f;

    // Private fields
    private UIPanelBase mainPanel;
    private Dictionary<string, UIPanelBase> panelDictionary = new Dictionary<string, UIPanelBase>();

    // 패널 스택 — index 0은 항상 메인 패널(base, 절대 pop되지 않음), Count-1이 현재 top(화면에 보이는 패널)
    // push(ShowPanel)=화면 전환(위에 쌓기), pop(HideCurrentPanel/HidePanel)=top만 닫기(그 아래가 자동으로 다시 top이 되어 노출) — 그 이상의 연산 없음
    private readonly List<UIPanelBase> m_panelStack = new List<UIPanelBase>();

    // Popup Layer System
    private const string POPUP_PREFAB_PATH = "Prefabs/UI/Popup";
    private RectTransform[] m_popupContainers;                               // [EPopupLayer] → container
    private Stack<UIPopupBase>[] m_popupStacks;                              // [EPopupLayer] → active stack
    private readonly Dictionary<string, Queue<UIPopupBase>> m_popupPool = new(); // prefabName → free instances
    private readonly Queue<ConfirmPopupConfig> m_confirmPopupQueue = new();  // 팝업 큐: 겹침 방지
    private bool m_isConfirmPopupShowing;
    private readonly Queue<System.Action> m_waitingPopupQueue = new();       // 열린 팝업이 모두 닫히면 순서대로 띄울 자동 팝업(셀 보상/레벨업)
    private UIPopupNetworkWait m_networkWaitPopup;   // 서버 요청 대기 화면 — 풀/스택 없이 한 인스턴스를 재사용
    private bool m_networkWaitLoadFailed;            // 프리팹 로드 실패 시 매 요청마다 에러 로그가 반복되지 않게 함
    private Canvas mainCanvas;

    // UI 컨테이너
    protected RectTransform m_gaugeBarContainer;
    protected RectTransform m_generalContainer;
    protected RectTransform m_tutorialContainer;

    private bool m_tutorialGeneralUIBlocked; // TutorialUI가 dim 없이(3D 조작은 열어두고) 일반 UI만 막는 스텝일 때 true

    protected override void Awake()
    {
        base.Awake();
        mainCanvas = GetComponentInParent<Canvas>();
        if (mainCanvas == null)
            mainCanvas = FindFirstObjectByType<Canvas>();

        // 빈 공간 터치 시 현재 열린 오버레이 패널을 닫는 로직 — 특정 패널(UIPanelSpace 등)이 아니라 항상 살아있는
        // UIManager 자신이 구독해야 함. 그 패널 자체가 하이드될 수 있는 상태라 리스너가 같이 끊기면 안 되기 때문
        EventManager.Subscribe_EmptySpaceTapped(OnEmptySpaceTapped);
        EventManager.Subscribe_TutorialGeneralUIBlockedChanged(OnTutorialGeneralUIBlockedChanged);
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        EventManager.Unsubscribe_EmptySpaceTapped(OnEmptySpaceTapped);
        EventManager.Unsubscribe_TutorialGeneralUIBlockedChanged(OnTutorialGeneralUIBlockedChanged);
    }

    private void OnEmptySpaceTapped()
    {
        // 튜토리얼이 dim 없이 진행 중(예: "인접 셀로 이동해보세요")일 때 빈 공간을 잘못 눌러 패널이 닫혀버리면
        // 튜토리얼 자체가 진행 불가능해짐 — 이 구간에서만 패널 닫힘을 막고, 3D 카메라 드래그/셀 클릭은 이 경로를 타지 않아 영향 없음
        if (m_tutorialGeneralUIBlocked == true) return;

        HideCurrentPanel(); // top이 base(메인 패널)뿐이면 내부에서 안전하게 no-op
    }

    private void OnTutorialGeneralUIBlockedChanged(bool isBlocked)
    {
        m_tutorialGeneralUIBlocked = isBlocked;
    }

    public virtual void InitializeUIManager()
    {
        InitializeContainers();
    }

    // 곡면(엣지) 디스플레이 대비 좌우 마진 비율 — SafeAreaRoot·레터박스 커버 바·GaugeBar 컬링이 공유
    public const float CURVED_EDGE_MARGIN = 0f;

    // 컨테이너 초기화 (하이라키 순서 = 렌더 순서) — 컨테이너들은 씬/캔버스에 미리 만들어둔 것을 찾아서 씀(동적 생성 아님)
    protected void InitializeContainers()
    {
        m_gaugeBarContainer = FindContainer("UIGaugeBarContainer");
        m_generalContainer  = FindContainer("UIGeneralContainer");

        int layerCount = (int)EPopupLayer.Count;
        m_popupContainers = new RectTransform[layerCount];
        m_popupStacks     = new Stack<UIPopupBase>[layerCount];

        m_popupContainers[(int)EPopupLayer.Normal]  = FindContainer("UIPopupNormalContainer");
        m_popupContainers[(int)EPopupLayer.Overlay] = FindContainer("UIPopupOverlayContainer");

        for (int i = 0; i < layerCount; i++)
            m_popupStacks[i] = new Stack<UIPopupBase>();
        m_waitingPopupQueue.Clear(); // 이전 씬에서 대기하던 팝업은 버림

        m_tutorialContainer = FindContainer("UITutorialContainer");

        
    }

    // 씬에 미리 만들어둔 컨테이너를 이름으로 찾음 — Canvas/SafeAreaRoot/{name} 경로 고정 (SafeAreaRoot는 컴포넌트만 비활성화된 채 오브젝트는 유지됨)
    // 없으면 에러 로그(씬 세팅 누락)
    private RectTransform FindContainer(string name)
    {
        Transform safeAreaRoot = mainCanvas != null ? mainCanvas.transform.Find("SafeAreaRoot") : null;
        if (safeAreaRoot == null)
        {
            Debug.LogError("SafeAreaRoot not found under canvas");
            return null;
        }

        Transform found = safeAreaRoot.Find(name);
        if (found == null)
        {
            Debug.LogError($"Container not found under SafeAreaRoot: {name}");
            return null;
        }
        return found as RectTransform;
    }

    // SafeAreaRoot의 anchorMin/Max.x가 실제 좌우 안전영역 마진 비율 — 카메라 뷰포트 등 화면 전체 기준 좌표계를
    // 쓰는 시스템이 UI와 같은 좌표계로 맞추려 할 때 참조(CameraController 참고)
    public RectTransform GetSafeAreaRootRect()
    {
        return mainCanvas != null ? mainCanvas.transform.Find("SafeAreaRoot") as RectTransform : null;
    }

    // 씬에 Canvas가 여러 개(DebugOverlay 등)여도 항상 실제 UI 캔버스를 가리킴 — FindFirstObjectByType<Canvas>()의 모호성 회피용
    public Canvas GetMainCanvas()
    {
        return mainCanvas;
    }

    public RectTransform GetGaugeBarContainer() => m_gaugeBarContainer;
    public RectTransform GetGeneralContainer()   => m_generalContainer;
    public RectTransform GetTutorialContainer()  => m_tutorialContainer;

    protected void InitializePanels()
    {
        foreach (var panel in panelDictionary.Values)
        {
            if (panel.gameObject != null)
            {
                if (panel.bMainPanel)
                {
                    if (mainPanel != null)
                        Debug.LogError("main UIPanel is Two more!!");
                    else
                        mainPanel = panel;
                }
                panel.gameObject.SetActive(false);
            }
        }
    }

    private UIPanelBase GetTop()
    {
        return m_panelStack.Count > 0 ? m_panelStack[m_panelStack.Count - 1] : null;
    }

    // 패널 하나를 top으로 push — 이미 top이면 무시, 스택 어딘가(base 제외)에 이미 있으면 그 자리에서 제거 후 top으로 재삽입(중복 push 금지)
    public void ShowPanel(string panelName)
    {
        if (panelDictionary.TryGetValue(panelName, out UIPanelBase targetPanel) == false) return;

        // 메인 패널(base)은 일반 push/pop 대상이 아니라 "홈으로 복귀"라는 별개 의미 — ShowMainPanel로 위임
        if (targetPanel == mainPanel)
        {
            ShowMainPanel();
            return;
        }

        UIPanelBase top = GetTop();
        if (top == targetPanel) return;

        int existingIndex = m_panelStack.IndexOf(targetPanel);
        if (existingIndex >= 0)
            m_panelStack.RemoveAt(existingIndex); // 이미 스택에 있었다면(항상 top이 아닌 채로는 발생하면 안 됨) 자리만 제거 — 이미 비활성 상태라 별도 Hide 불필요

        if (top != null)
            HidePanelInternal(top);

        m_panelStack.Add(targetPanel);
        ShowPanelInternal(targetPanel);
        EventManager.TriggerCurrentPanelChanged(targetPanel.panelName);
    }

    // top을 가리지 않은 채(계속 보이는 상태로 둔 채) 그 위에 패널을 겹쳐서 push — 대치 화면에서 적 함선 클릭 시
    // UIPanelFleet을 읽기전용으로 여는 경우처럼, 아래 패널의 3D 카메라 뷰가 가려지면 안 되는 특수 케이스 전용.
    // 일반적인 화면 전환(탭 전환 등)에는 반드시 ShowPanel(이전 top을 가림)을 사용할 것
    public void ShowPanelOverlappingCurrent(string panelName)
    {
        if (panelDictionary.TryGetValue(panelName, out UIPanelBase targetPanel) == false) return;
        if (targetPanel == mainPanel) return; // base는 이 방식으로 다루지 않음

        UIPanelBase top = GetTop();
        if (top == targetPanel) return;

        int existingIndex = m_panelStack.IndexOf(targetPanel);
        if (existingIndex >= 0)
            m_panelStack.RemoveAt(existingIndex);

        // 의도적으로 top을 HidePanelInternal하지 않음 — 계속 보이는 채로 둠
        m_panelStack.Add(targetPanel);
        ShowPanelInternal(targetPanel);
        EventManager.TriggerCurrentPanelChanged(targetPanel.panelName);
    }

    // 최초 부팅 시: 메인 패널을 스택 base(index 0)로 등록. 이후 호출되면: 위에 쌓인 모든 패널을 닫고 base만 남김("홈으로 복귀")
    public void ShowMainPanel()
    {
        if (mainPanel == null) return;

        if (m_panelStack.Count == 0)
        {
            m_panelStack.Add(mainPanel);
            ShowPanelInternal(mainPanel);
            EventManager.TriggerCurrentPanelChanged(mainPanel.panelName);
            return;
        }

        while (m_panelStack.Count > 1)
            PopTop();
    }

    // top을 하나 pop — base(메인 패널)는 절대 제거하지 않음(스택에 base만 남아있으면 안전하게 아무 일도 안 함)
    public void HideCurrentPanel()
    {
        PopTop();
    }

    private void PopTop()
    {
        if (m_panelStack.Count <= 1) return;

        UIPanelBase removed = m_panelStack[m_panelStack.Count - 1];
        m_panelStack.RemoveAt(m_panelStack.Count - 1);
        HidePanelInternal(removed);

        UIPanelBase newTop = m_panelStack[m_panelStack.Count - 1];
        ShowPanelInternal(newTop);
        EventManager.TriggerCurrentPanelChanged(newTop.panelName);
    }

    // 이름으로 지정한 패널을 닫음 — 닫기는 항상 top만 가능하므로, 그 패널이 지금 top일 때만 동작(top이 아니면 무시)
    public void HidePanel(string panelName)
    {
        if (panelDictionary.TryGetValue(panelName, out UIPanelBase targetPanel) == false) return;
        if (GetTop() != targetPanel) return;
        PopTop();
    }

    public void TogglePanel(string panelName)
    {
        if (panelDictionary.TryGetValue(panelName, out UIPanelBase targetPanel) == false) return;

        if (GetTop() == targetPanel)
            HideCurrentPanel();
        else
            ShowPanel(panelName);
    }

    // top이 아닌(이미 다른 패널에 덮여 숨겨진) 패널을 스택에서 조용히 제거 — Show/Hide 훅이나 애니메이션을 전혀 트리거하지 않고
    // 리스트에서만 빠짐(위/아래 패널 어느 쪽도 건드리지 않음). "이 패널 위로 곧바로 다른 패널이 대신 덮일 것"을 호출부가 이미 알고
    // 처리한 뒤(예: 대치화면 → 전투화면 전환처럼 push로 자연스럽게 가려진 뒤) 남은 자리를 정리할 때만 사용.
    // top인 패널에는 사용하면 안 됨(그 경우 HidePanel/HideCurrentPanel로 정상적으로 pop해야 아래 패널이 제대로 다시 노출됨)
    public void RemoveHiddenPanelFromStack(string panelName)
    {
        if (panelDictionary.TryGetValue(panelName, out UIPanelBase targetPanel) == false) return;

        int index = m_panelStack.IndexOf(targetPanel);
        if (index <= 0) return; // base는 대상 아님, 없으면 무시
        if (index == m_panelStack.Count - 1) return; // top이면 여기서 다루지 않음

        m_panelStack.RemoveAt(index);
    }

    private void ShowPanelInternal(UIPanelBase panel)
    {
        if (panel.gameObject == null) return;

        panel.transform.SetAsLastSibling(); // 최근에 연 패널이 하이라키 최상단(=렌더 최상위)에 오도록 — 이전에 열려있던 패널을 가리며 나타남

        if (useAnimation == true)
            StartPanelAnimation(panel.gameObject, true);
        else
            panel.gameObject.SetActive(true);

        panel.OnShowUIPanel();
    }

    private void HidePanelInternal(UIPanelBase panel)
    {
        if (panel == null || panel.gameObject == null) return;

        if (useAnimation == true)
            StartPanelAnimation(panel.gameObject, false);
        else
            panel.gameObject.SetActive(false);

        panel.OnHideUIPanel();
    }

    // 패널(GameObject)별로 현재 실행 중인 전환 코루틴 추적 — 더블클릭 등으로 같은 패널에 Show/Hide가 연속 호출되면
    // 이전 코루틴을 먼저 취소해야 함. 안 그러면 두 코루틴이 같은 CanvasGroup.alpha를 서로 다른 방향으로 덮어쓰다가
    // 나중에 끝난 쪽이 최종 상태(SetActive(false) 포함)를 그대로 확정시켜버려 패널이 뜨지도 닫히지도 않는 상태로 멈춤
    private readonly Dictionary<GameObject, Coroutine> m_panelAnimCoroutines = new();

    private void StartPanelAnimation(GameObject panel, bool show)
    {
        if (m_panelAnimCoroutines.TryGetValue(panel, out Coroutine running) == true && running != null)
            StopCoroutine(running);

        m_panelAnimCoroutines[panel] = StartCoroutine(AnimatePanel(panel, show));
    }

    private System.Collections.IEnumerator AnimatePanel(GameObject panel, bool show)
    {
        CanvasGroup canvasGroup = GetOrAddCanvasGroup(panel);

        // 하드코딩된 0f/1f가 아니라 현재 알파에서 이어감 — 취소된 이전 전환 도중의 알파값에서 자연스럽게 이어받아
        // 재시작 시 화면이 뚝 끊기며 튀는 현상을 방지
        float startAlpha = canvasGroup.alpha;

        if (show == true)
        {
            panel.SetActive(true);

            float elapsed = 0f;
            while (elapsed < animationDuration)
            {
                elapsed += Time.deltaTime;
                canvasGroup.alpha = Mathf.Lerp(startAlpha, 1f, elapsed / animationDuration);
                yield return null;
            }
            canvasGroup.alpha = 1f;
        }
        else
        {
            float elapsed = 0f;
            while (elapsed < animationDuration)
            {
                elapsed += Time.deltaTime;
                canvasGroup.alpha = Mathf.Lerp(startAlpha, 0f, elapsed / animationDuration);
                yield return null;
            }
            canvasGroup.alpha = 0f;
            panel.SetActive(false);
        }
    }

    private CanvasGroup GetOrAddCanvasGroup(GameObject obj)
    {
        CanvasGroup canvasGroup = obj.GetComponent<CanvasGroup>();
        if (canvasGroup == null)
            canvasGroup = obj.AddComponent<CanvasGroup>();
        return canvasGroup;
    }

    // panelDictionary는 UIPanelBase로만 저장되어 있어, 개별 패널 고유 API(버튼 콜백 주입 등)를 호출하려면 구체 타입으로 캐스팅해서 꺼내야 함
    public T GetPanel<T>(string panelName) where T : UIPanelBase
    {
        if (panelDictionary.TryGetValue(panelName, out UIPanelBase panel) == false) return null;
        return panel as T;
    }

    public void AddPanel(UIPanelBase panelBase)
    {
        panelDictionary[panelBase.panelName] = panelBase;
        panelBase.gameObject.SetActive(false);
    }

    public void RemovePanel(string panelName)
    {
        if (panelDictionary.TryGetValue(panelName, out UIPanelBase panel) == false) return;

        int index = m_panelStack.IndexOf(panel);
        if (index > 0) // base(0)는 제거 대상이 되면 안 됨
            m_panelStack.RemoveAt(index);

        panelDictionary.Remove(panelName);

        Debug.Log($"Removed panel: {panelName}");
    }

    public bool IsPanelActive(string panelName)
    {
        if (panelDictionary.TryGetValue(panelName, out UIPanelBase panel) == false) return false;
        return panel.gameObject.activeInHierarchy;
    }

    public string GetCurrentActivePanelName()
    {
        UIPanelBase top = GetTop();
        return top != null ? top.panelName : "";
    }

    public bool IsMainPanelActive()
    {
        return mainPanel != null && mainPanel.gameObject.activeInHierarchy;
    }

    // 현재 top 패널의 CanvasGroup.interactable만 토글 — blocksRaycasts는 건드리지 않으므로 패널이 화면에서 차지하는
    // 레이캐스트 차단 범위는 그대로 유지됨(그 바깥 3D 뷰 등은 영향 없음). 튜토리얼 Custom 트리거 대기 중처럼
    // 패널 안 버튼만 잠깐 막고 싶을 때 사용
    // interactable=false로 잠갔던 패널을 기억해뒀다가, 나중에 true로 풀 때 "그 시점의 top"이 아니라 실제로 잠갔던
    // 그 패널을 정확히 풀어줌 — 잠긴 채로 있는 동안 배틀 종료 등으로 top이 바뀌면(예: UIPanelBattle이 잠긴 채 pop되고
    // 그리드 패널이 새 top이 됨) 그냥 "지금 top"만 풀어서는 원래 잠갔던 패널이 계속 잠긴 채로 남는 문제가 있었음
    private UIPanelBase m_interactableLockedPanel;

    public void SetTopPanelInteractable(bool interactable)
    {
        if (interactable == false)
        {
            UIPanelBase top = GetTop();
            if (top == null || top.gameObject == null) return;

            m_interactableLockedPanel = top;
            GetOrAddCanvasGroup(top.gameObject).interactable = false;
            return;
        }

        if (m_interactableLockedPanel != null && m_interactableLockedPanel.gameObject != null)
            GetOrAddCanvasGroup(m_interactableLockedPanel.gameObject).interactable = true;
        m_interactableLockedPanel = null;

        // 혹시 모를 안전망으로 현재 top도 같이 원복(위에서 이미 처리됐으면 중복 대입일 뿐 무해함)
        UIPanelBase currentTop = GetTop();
        if (currentTop != null && currentTop.gameObject != null)
            GetOrAddCanvasGroup(currentTop.gameObject).interactable = true;
    }

    public bool CanCameraMove()
    {
        UIPanelBase top = GetTop();
        return top != null && top.bCameraMove;
    }

    // 메인 UI 진입 버튼 등이 "지금 화면에 base(메인 패널) 외에 아무것도 없는가"를 판단하는 데 사용 — 1이면 base만 남은 기본 상태
    public int GetPanelStackDepth()
    {
        return m_panelStack.Count;
    }

    // 패널 스택 맨 위 패널의 panelName — 스택이 비어 있으면 빈 문자열
    public string GetTopPanelName()
    {
        if (m_panelStack.Count == 0) return "";
        return m_panelStack[m_panelStack.Count - 1].panelName;
    }

    // ---------------------------------------------------------------------------------
    // Popup Layer System
    // ---------------------------------------------------------------------------------

    // 팝업 인스턴스 취득: 풀에 여유 인스턴스 있으면 재사용, 없으면 새로 생성
    private T GetOrCreatePopup<T>(string prefabName, EPopupLayer layer) where T : UIPopupBase
    {
        if (m_popupPool.TryGetValue(prefabName, out Queue<UIPopupBase> pool) && pool.Count > 0)
        {
            UIPopupBase cached = pool.Dequeue();
            cached.gameObject.SetActive(true);
            // 풀에서 꺼낸 인스턴스는 이전 사용 시점의 형제 인덱스에 그대로 남아있어, 그 뒤 다른 팝업이 새로 추가됐다면
            // 렌더 순서상 뒤(아래)에 깔려 화면에 안 보이고 클릭도 위 팝업에 가로채임 — 항상 최상단으로 올려야 함
            cached.transform.SetAsLastSibling();
            return cached as T;
        }

        GameObject prefab = ResourceManager.Instance.Load<GameObject>($"{POPUP_PREFAB_PATH}/{prefabName}");
        if (prefab == null)
        {
            Debug.LogError($"Failed to load popup prefab: {POPUP_PREFAB_PATH}/{prefabName}");
            return null;
        }

        RectTransform container = m_popupContainers[(int)layer];
        if (container == null)
        {
            Debug.LogError($"Popup container not found for layer: {layer}");
            return null;
        }

        GameObject obj = Instantiate(prefab, container);
        obj.name = prefab.name;
        if (obj.TryGetComponent(out T popup) == false)
        {
            Debug.LogError($"{typeof(T).Name} component not found on prefab: {prefabName}");
            Destroy(obj);
            return null;
        }

        obj.SetActive(true);
        return popup;
    }

    // 현재 레이어 top을 닫고 새 팝업으로 교체 (Normal 레이어 기본 동작)
    private void ReplacePopup(UIPopupBase popup, EPopupLayer layer)
    {
        CloseTopPopup(layer);
        m_popupStacks[(int)layer].Push(popup);
    }

    // 현재 레이어 top을 유지한 채 위에 새 팝업을 쌓음 (Overlay 기본 동작, 추후 Normal에도 사용 가능)
    private void PushPopup(UIPopupBase popup, EPopupLayer layer)
    {
        m_popupStacks[(int)layer].Push(popup);
    }

    // 레이어 top 팝업을 닫고 풀로 반환
    private void CloseTopPopup(EPopupLayer layer)
    {
        Stack<UIPopupBase> stack = m_popupStacks[(int)layer];
        if (stack.Count == 0) return;

        UIPopupBase popup = stack.Pop();
        ReturnToPool(popup);
    }

    // 지정한 팝업만 닫음 — 그 위에 다른 팝업이 쌓여 있어도 위 팝업은 순서 그대로 유지
    private void ClosePopup(UIPopupBase popup, EPopupLayer layer)
    {
        Stack<UIPopupBase> stack = m_popupStacks[(int)layer];
        if (stack.Contains(popup) == false) return;

        if (stack.Peek() == popup)
        {
            CloseTopPopup(layer);
            ShowNextWaitingPopup();
            return;
        }

        UIPopupBase[] topToBottom = stack.ToArray();
        stack.Clear();
        for (int i = topToBottom.Length - 1; i >= 0; i--)
        {
            if (topToBottom[i] != popup)
                stack.Push(topToBottom[i]);
        }
        ReturnToPool(popup);
    }

    // Overlay 층에 표시 중이거나 표시를 기다리는 팝업이 있는지
    public bool HasOverlayPopupOpenOrWaiting()
    {
        if (m_isConfirmPopupShowing == true || m_waitingPopupQueue.Count > 0) return true;
        return m_popupStacks != null && m_popupStacks[(int)EPopupLayer.Overlay].Count > 0;
    }

    // 게임 진행 중 자동으로 뜨는 팝업 — 열린 팝업이 있으면 닫힌 뒤 순서대로 표시
    // 열린 팝업 안의 버튼이 띄우는 확인 팝업은 그 위에 바로 떠야 하므로 이 경로를 쓰지 않음
    private void ShowPopupInOrder(System.Action show)
    {
        if (HasOverlayPopupOpenOrWaiting() == true)
        {
            m_waitingPopupQueue.Enqueue(show);
            return;
        }
        show();
    }

    // 열려 있거나 순서를 기다리는 팝업이 모두 닫힌 뒤 실행(없으면 즉시 실행)
    public void RunAfterPopupsClosed(System.Action action)
    {
        ShowPopupInOrder(action);
    }

    private void ShowNextWaitingPopup()
    {
        if (m_waitingPopupQueue.Count == 0) return;
        if (m_isConfirmPopupShowing == true || m_popupStacks[(int)EPopupLayer.Overlay].Count > 0) return;

        System.Action show = m_waitingPopupQueue.Dequeue();
        show();
        ShowNextWaitingPopup(); // 팝업을 열지 않는 동작이었다면 이어서 다음 순서를 처리
    }

    private void ReturnToPool(UIPopupBase popup)
    {
        popup.HidePopup();
        string key = popup.gameObject.name;
        if (m_popupPool.TryGetValue(key, out Queue<UIPopupBase> pool) == false)
        {
            pool = new Queue<UIPopupBase>();
            m_popupPool[key] = pool;
        }
        pool.Enqueue(popup);
    }

    // ---------------------------------------------------------------------------------
    // Show Popup API
    // ---------------------------------------------------------------------------------

    // 확인 팝업 — 이미 표시 중이면 큐에 적재, 닫힐 때 자동으로 다음 팝업 표시
    public void ShowConfirmPopup(ConfirmPopupConfig config)
    {
        m_confirmPopupQueue.Enqueue(config);
        if (m_isConfirmPopupShowing == false)
            ShowNextConfirmPopup();
    }

    private void ShowNextConfirmPopup()
    {
        if (m_confirmPopupQueue.Count == 0)
        {
            m_isConfirmPopupShowing = false;
            ShowNextWaitingPopup();
            return;
        }

        m_isConfirmPopupShowing = true;
        ConfirmPopupConfig config = m_confirmPopupQueue.Dequeue();
        
        UIPopupConfirm popup = GetOrCreatePopup<UIPopupConfirm>("UIPopupConfirm", EPopupLayer.Overlay);
        if (popup == null) { ShowNextConfirmPopup(); return; }

        PushPopup(popup, EPopupLayer.Overlay);

        System.Action userConfirm = config.onConfirm;
        System.Action userCancel  = config.onCancel;
        System.Action userExtra   = config.onExtra;
        config.onConfirm = () => { userConfirm?.Invoke(); ClosePopup(popup, EPopupLayer.Overlay); ShowNextConfirmPopup(); };
        config.onCancel  = userCancel != null
            ? () => { userCancel.Invoke(); ClosePopup(popup, EPopupLayer.Overlay); ShowNextConfirmPopup(); }
            : (System.Action)null;
        config.onExtra   = userExtra != null
            ? () => { userExtra.Invoke(); ClosePopup(popup, EPopupLayer.Overlay); ShowNextConfirmPopup(); }
            : (System.Action)null;

        popup.ShowPopupConfirm(config);
    }

    // 서버 요청 대기 화면 — 팝업 스택과 무관한 단일 인스턴스. blockInput=투명 입력 차단막, showSpinner=스피너/메시지, 둘 다 false면 숨김
    public void SetNetworkWaitState(bool blockInput, bool showSpinner)
    {
        bool needShow = blockInput == true || showSpinner == true;
        if (needShow == false)
        {
            if (m_networkWaitPopup != null && m_networkWaitPopup.gameObject.activeSelf == true)
                m_networkWaitPopup.HidePopup();
            return;
        }

        if (m_networkWaitPopup == null && m_networkWaitLoadFailed == false)
        {
            m_networkWaitPopup = GetOrCreatePopup<UIPopupNetworkWait>("UIPopupNetworkWait", EPopupLayer.Overlay);
            m_networkWaitLoadFailed = m_networkWaitPopup == null;
        }
        if (m_networkWaitPopup == null) return;

        // 숨김 → 표시로 바뀌는 시점에만 최상단으로 올림 — 표시 중 갱신에서 올리면 그 위의 안내 팝업을 가림
        if (m_networkWaitPopup.gameObject.activeSelf == false)
        {
            m_networkWaitPopup.ShowPopup();
            m_networkWaitPopup.transform.SetAsLastSibling();
        }
        m_networkWaitPopup.SetState(blockInput, showSpinner);
    }

    // 커맨더 레벨업 알림 팝업 (서버 자동 레벨업 감지 시 호출) — 레벨을 표시(함선 수는 더 이상 레벨로 늘어나지 않아 표시 제외)
    // onClosed: 팝업이 확인 클릭 또는 자동 닫힘으로 닫힐 때 호출(선택)
    public void ShowCommanderLevelupNotify(int newLevel, System.Action onClosed = null)
    {
        ShowPopupInOrder(() => OpenCommanderLevelupNotify(newLevel, onClosed));
    }

    private void OpenCommanderLevelupNotify(int newLevel, System.Action onClosed)
    {
        SoundManager.Instance.PlayFX(EFx.Commander_Level_Up);
        Color defaultColor = CommonUtility.PaletteColor("General.Bright1");
        var rows = new List<(string label, string value, Color? color)>
        {
            ("UI_CommanderLevel", newLevel.ToString(), defaultColor),
        };
        ShowConfirmPopup(new ConfirmPopupConfig
        {
            message            = LocalizationManager.Instance.Get("UIPopupMessage_CommanderLevelupMessage"),
            resultRows         = rows,
            resultRowsVertical = true,
            onConfirm          = () => { if (onClosed != null) onClosed(); },
            autoCloseSec       = 10f,
        });
    }

    // 셀 클리어 보상(광물/경험치 안내 + 보상카드 구매) 통합 팝업 — 카드는 클릭 즉시 구매되고(별도 확인 없음), 닫기 버튼을 눌러야 다음으로 진행됨
    // rewardAmount: 일반 셀 클리어는 이번에 획득한 기본 광물(약탈/탐사 제외), 탈출 셀은 그 존의 탈출 보상 경험치(미리보기) — isEscapeCell로 어느 쪽인지 구분해 표시
    // scavengedMineral/scoutedMineral: 이번 전투의 함재기 약탈분/탐사분 광물 — 기본 광물과 별도 행으로 표시(0이면 행 숨김)
    public void ShowRewardCardSelectPopup(int rewardAmount, System.Collections.Generic.List<string> candidateCardIds, bool isEscapeCell, int zoneNumber, int cellRow, int cellCol, int rerollRemain, int rerollNextChargeSec, System.Action onClosed, int scavengedMineral = 0, int scoutedMineral = 0, int expGained = 0, int escapeAchievementPoint = 0)
    {
        ShowPopupInOrder(() => OpenRewardCardSelectPopup(rewardAmount, candidateCardIds, isEscapeCell, zoneNumber, cellRow, cellCol, rerollRemain, rerollNextChargeSec, onClosed, scavengedMineral, scoutedMineral, expGained, escapeAchievementPoint));
    }

    private void OpenRewardCardSelectPopup(int rewardAmount, System.Collections.Generic.List<string> candidateCardIds, bool isEscapeCell, int zoneNumber, int cellRow, int cellCol, int rerollRemain, int rerollNextChargeSec, System.Action onClosed, int scavengedMineral, int scoutedMineral, int expGained, int escapeAchievementPoint)
    {
        UIPopupRewardCardSelect popup = GetOrCreatePopup<UIPopupRewardCardSelect>("UIPopupRewardCardSelect", EPopupLayer.Overlay);
        if (popup == null) return;

        PushPopup(popup, EPopupLayer.Overlay);

        popup.ShowPopupRewardCardSelect(rewardAmount, candidateCardIds, isEscapeCell, zoneNumber, cellRow, cellCol, rerollRemain, rerollNextChargeSec, () =>
        {
            ClosePopup(popup, EPopupLayer.Overlay);
            onClosed?.Invoke();
        }, scavengedMineral, scoutedMineral, expGained, escapeAchievementPoint);
    }

    // 이벤트(Treasure) 셀 무료 보상 선택 — 선택이 서버에 확정되면 팝업을 닫고 응답을 넘김
    public void ShowTreasureSelectPopup(System.Collections.Generic.List<TreasureChoiceInfo> choices, int zoneNumber, System.Action<SelectTreasureRewardResponse> onSelected)
    {
        ShowPopupInOrder(() => OpenTreasureSelectPopup(choices, zoneNumber, onSelected));
    }

    private void OpenTreasureSelectPopup(System.Collections.Generic.List<TreasureChoiceInfo> choices, int zoneNumber, System.Action<SelectTreasureRewardResponse> onSelected)
    {
        UIPopupTreasureSelect popup = GetOrCreatePopup<UIPopupTreasureSelect>("UIPopupTreasureSelect", EPopupLayer.Overlay);
        if (popup == null) return;

        PushPopup(popup, EPopupLayer.Overlay);

        popup.ShowPopupTreasureSelect(choices, zoneNumber, data =>
        {
            ClosePopup(popup, EPopupLayer.Overlay);
            if (onSelected != null)
                onSelected.Invoke(data);
        });
    }


    // 커맨더 이름 변경 팝업
    public void ShowRenameCommanderPopup(System.Action onRenameSuccess = null)
    {
        UIPopupRenameCommander popup = GetOrCreatePopup<UIPopupRenameCommander>("UIPopupRenameCommander", EPopupLayer.Normal);
        if (popup == null) return;

        ReplacePopup(popup, EPopupLayer.Normal);
        popup.ShowPopupRenameCommander(
            onClose: () => CloseTopPopup(EPopupLayer.Normal),
            onRenameSuccess: onRenameSuccess
        );
    }

    // 보상코드 입력 팝업
    public void ShowRedeemCodePopup()
    {
        UIPopupRedeemCode popup = GetOrCreatePopup<UIPopupRedeemCode>("UIPopupRedeemCode", EPopupLayer.Normal);
        if (popup == null) return;

        ReplacePopup(popup, EPopupLayer.Normal);
        popup.ShowPopupRedeemCode(onClose: () => CloseTopPopup(EPopupLayer.Normal));
    }

    // 상점 팝업 — 상단 VIP, 하단 영구 상품 3종(UIVipButton에서 오픈)
    public void ShowShopPopup()
    {
        UIPopupShop popup = GetOrCreatePopup<UIPopupShop>("UIPopupShop", EPopupLayer.Normal);
        if (popup == null) return;

        ReplacePopup(popup, EPopupLayer.Normal);
        popup.ShowPopupShop(onClose: () => CloseTopPopup(EPopupLayer.Normal));
    }

    // 업적포인트 구매 팝업 — 업적 화면의 + 버튼에서 오픈
    public void ShowAchievementPointShopPopup()
    {
        UIPopupAchievementPointShop popup = GetOrCreatePopup<UIPopupAchievementPointShop>("UIPopupAchievementPointShop", EPopupLayer.Normal);
        if (popup == null) return;

        ReplacePopup(popup, EPopupLayer.Normal);
        popup.ShowPopupAchievementPointShop(onClose: () => CloseTopPopup(EPopupLayer.Normal));
    }

    // 함선 로드아웃 슬롯의 모듈 레벨업 팝업(UIShipLoadoutEditorView의 ManageButton에서 오픈) — 업적포인트 기반 아키타입단위 영구강화(M6)
    // onClosed: 팝업이 닫힌 뒤 호출(레벨업으로 바뀐 값을 호출 화면이 다시 그릴 때 사용) — 필요 없으면 null
    public void ShowModuleReinforcePopup(string hullArchetype, EModuleType moduleType, int slotIndex, System.Action onClosed = null)
    {
        UIPopupModuleReinforce popup = GetOrCreatePopup<UIPopupModuleReinforce>("UIPopupModuleReinforce", EPopupLayer.Normal);
        if (popup == null) return;

        ReplacePopup(popup, EPopupLayer.Normal);
        popup.ShowPopupModuleReinforce(hullArchetype, moduleType, slotIndex,
            onClose: () =>
            {
                CloseTopPopup(EPopupLayer.Normal);
                if (onClosed != null) onClosed();
            });
    }

    // 자원 충전 팝업 — 슬라이더로 충전량을 정해 충전. onCharged: (자원 현재치, 광물 현재치) 서버 권위값
    public void ShowChargeResourcePopup(System.Action<int, int> onCharged)
    {
        UIPopupChargeResource popup = GetOrCreatePopup<UIPopupChargeResource>("UIPopupChargeResource", EPopupLayer.Overlay);
        if (popup == null) return;

        PushPopup(popup, EPopupLayer.Overlay);
        popup.ShowPopupChargeResource(() => ClosePopup(popup, EPopupLayer.Overlay), onCharged);
    }

    // 상대 지휘관 상세 정보 팝업 — 서버 상세 조회(실시간) 후 표시. 랭킹/PVP 화면 위에 쌓아야 하므로 Overlay 층에 push
    // onConfirm: PVP 공격 확인용(취소/확인 버튼, 확인 시 팝업을 닫고 호출) — null이면 열람 전용(닫기 버튼)
    public void ShowOpponentDetailPopup(long targetCommanderId, System.Action onConfirm = null)
    {
        PvpOpponentDetailRequest request = new PvpOpponentDetailRequest { targetCommanderId = targetCommanderId };
        NetworkManager.Instance.PvpOpponentDetail(request, response =>
        {
            if (response == null || response.errorCode != 0 || response.data == null)
            {
                int errorCode = response != null ? response.errorCode : 0;
                NetworkManager.Instance.ShowRequestFailedPopup(errorCode);
                return;
            }

            UIPopupOpponentDetail popup = GetOrCreatePopup<UIPopupOpponentDetail>("UIPopupOpponentDetail", EPopupLayer.Overlay);
            if (popup == null) return;

            PushPopup(popup, EPopupLayer.Overlay);
            popup.ShowPopupOpponentDetail(response.data, () => ClosePopup(popup, EPopupLayer.Overlay), onConfirm);
        });
    }

    // 외부 라이센스 고지 팝업
    public void ShowLicensePopup()
    {
        UIPopupLicense popup = GetOrCreatePopup<UIPopupLicense>("UIPopupLicense", EPopupLayer.Normal);
        if (popup == null) return;

        ReplacePopup(popup, EPopupLayer.Normal);
        popup.ShowPopupLicense(() => CloseTopPopup(EPopupLayer.Normal));
    }

    // 공지 팝업 — notices가 null이면 팝업이 목록을 새로 받음(공지 버튼), 있으면 그대로 사용(로그인 시 자동 표시)
    // autoOpenSingleUnread: 안 읽은 공지가 1개뿐이면 목록 대신 그 본문을 바로 엶
    public void ShowNoticePopup(List<NoticeItem> notices = null, bool autoOpenSingleUnread = false)
    {
        UIPopupNotice popup = GetOrCreatePopup<UIPopupNotice>("UIPopupNotice", EPopupLayer.Normal);
        if (popup == null) return;

        ReplacePopup(popup, EPopupLayer.Normal);
        popup.ShowPopupNotice(notices, autoOpenSingleUnread, () => CloseTopPopup(EPopupLayer.Normal));
    }

}
