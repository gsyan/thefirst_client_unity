// 함대편성 UI — FleetComposition 기반, UIManager가 관리하는 독립 패널(다른 진입 화면과 배타적)
// 배치된 함선 전방/후방 토글, 클릭 시 성능 컬럼에 상세 스탯 표시, 타입선택 버튼으로 함체 교체(UIHullPickerView)
// 상단 FleetStats(항상 보이는 지휘력/배치 수 요약)와 2열(함대구성/성능)은 역할이 분리됨 —
// 성능 컬럼은 순수하게 "선택한 함선의 상세 스탯"만 담당(선택 없으면 비어있음)
// 이 패널이 열리면 화면 좌측 3D 카메라 viewport를 축소해 우측에 자리를 만듦(카메라 애니메이션은 CameraController가 담당,
// 여기서는 열고 닫을 시점과 목표 폭만 결정) — 애니메이션이 끝나기 전엔 내용을 CanvasGroup으로 가려둠(구 TabSystem deferReveal 대체)
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UIPanelFleet : UIPanelBase
{
    [SerializeField] private RowLabelValue m_commandPowerRow; // 상단 FleetStats — 지휘력(사용량/최대치)
    [SerializeField] private UITacticsToggleRow m_tacticsToggleRow; // 상단 FleetStats — 전술 토글 6종(전투 화면과 동일 상태 공유)
    [SerializeField] private UIStatRow m_statsRowPrefab;    // 성능 컬럼 전용 — 선택한 함선의 상세 스탯
    [SerializeField] private UIPlacedShipRow m_placedShipRowPrefab;
    [SerializeField] private InfiniteScrollView m_placedShipsScrollView; // 배치된 함선 목록 — 세로 가상 스크롤(PlacedShipsContainer 아래 배치된 스크롤뷰)
    private bool m_placedShipRowActionsLocked; // 튜토리얼 등에서 행 선택 클릭은 유지한 채 함체교체 버튼/전후방 토글만 잠글 때 사용(OnPlacedShipItemBind에서 재적용)
    [SerializeField] private UIHullPickerView m_hullPicker; // 함선 타입선택 버튼을 누르면 뜨는 함체 선택 팝업(UIPanelFleet 루트 아래 내장, PlacedShipsContainer와는 별개)
    [SerializeField] private UIShipLoadoutEditorView m_shipLoadoutEditor; // 배치 행의 관리 버튼을 누르면 뜨는 슬롯별 모듈 on/off 편집 화면(읽기전용 모드에서는 버튼 비활성)

    [SerializeField] private RectTransform m_columnContainer; // 2열(함대구성/성능)을 감싸는 최상위 컨테이너 — Horizontal Layout Group. 각 열 안에도 Title+행 컨테이너를 감싸는 Vertical Layout Group이 있어, 리빌드는 이 최상위에서 한 번만 해도 하위가 전부 재계산됨
    [SerializeField] private RectTransform m_fleetStatsRoot; // FleetStats(최상위) — EnemyFleetStats와 배타적으로 켜고 끄는 대상. m_fleetStatsContainer는 그 자식으로, 레이아웃 리빌드 전용
    [SerializeField] private RectTransform m_fleetStatsContainer; // FleetStats/FleetStatsContainer — 상단 요약 행(m_commandPowerRow/자원 게이지) 레이아웃 리빌드 대상
    [SerializeField] private TMP_Text m_fleetManagementText; // FleetStatsContainer 상단 타이틀
    [SerializeField] private InfiniteScrollView m_statsScrollView; // 성능 컬럼 — 하단 "함선 수정" 버튼 자리 확보 위해 고정 높이+가상 스크롤로 변경(PlacedShipsScrollView와 동일 패턴)
    [SerializeField] private UIModuleCategoryIconRow m_beamModuleIcons; // 성능 컬럼 상단 모듈 현황 — 빔 슬롯
    [SerializeField] private UIModuleCategoryIconRow m_missileModuleIcons; // 미사일 슬롯
    [SerializeField] private UIModuleCategoryIconRow m_hangarModuleIcons; // 격납고 슬롯
    [SerializeField] private UIModuleCategoryIconRow m_etcModuleIcons; // 실드(인덱스0)+요격체(인덱스1) — 슬롯 배열이 아니라 서브타입 문자열 1개씩이라 두 카테고리를 한 줄로 묶음
    [SerializeField] private TMP_Text m_modulesTitleText; // 모듈 현황 아이콘 위 헤더("모듈")
    [SerializeField] private TMP_Text m_placedShipsTitleText; // Column_PlacedShips 헤더
    [SerializeField] private TMP_Text m_statsTitleText; // Column_Stats 헤더

    [SerializeField] private RectTransform m_enemyFleetStatsContainer; // EnemyFleetStats(최상위) — 읽기전용 모드(적 함대 열람) 전용, m_fleetStatsRoot와 배타적으로 켜짐
    [SerializeField] private TMP_Text m_enemyFleetManagementText; // EnemyFleetStatsContainer 상단 타이틀

    [Header("카메라 Viewport 애니메이션")]
    [SerializeField] private float m_animDuration = 0.3f;

    // 성능 컬럼(StatsScrollView) — InfiniteScrollView가 화면에 보이는 행만 OnStatsItemBind로 바인딩하므로,
    // 선택된 함선의 전체 스탯 항목은 여기 캐싱해두고 바인드 시점에 조회
    private List<ShipStatRowEntry> m_statEntries = new();

    // 배치된 함선 목록 — InfiniteScrollView가 화면에 보이는 행만 OnPlacedShipItemBind로 바인딩하므로,
    // 전체 슬롯 데이터/개수는 여기 캐싱해두고 바인드 시점에 조회
    private List<PlacedShipView> m_placedShipsCache = new();
    private int m_placedTotalSlotCount; // 잠긴 칸 포함 전체 슬롯 수(=InfiniteScrollView totalCount)
    private int m_placedOpenSlotCount;  // 잠기지 않은(배치 가능한) 슬롯 수

    private int m_selectedSlotIndex = -1; // 선택된 배치 슬롯 — -1이면 성능 컬럼은 비어있음. 함체 정보는 저장하지 않고 매번 슬롯에서 다시 조회(교체돼도 항상 최신 반영)

    // 읽기전용 모드(적 함대 열람) — true면 편집 전용 UI(3열/지휘력 요약/전후방 토글)를 숨기고 데이터도 FleetComposition 대신 m_targetFleet에서 읽음
    private bool m_isReadOnlyMode = false;
    private SpaceFleet m_targetFleet;

    // OpenForFleet가 세팅하고 OnShowUIPanel이 소비하는 1회성 요청 — ShowPanel()이 이미 열려있는 패널에는 OnShowUIPanel을 다시 호출하지 않으므로,
    // "이미 열려있는데 다른 함대로 전환" 케이스는 OpenForFleet가 직접 SwitchTargetFleet으로 처리하고 이 플래그는 소비하지 않음
    private bool m_hasPendingOpenRequest = false;
    private SpaceFleet m_pendingTargetFleet;
    private bool m_pendingIsReadOnly;

    private CanvasGroup m_canvasGroup;
    private System.Func<RectTransform> m_hullUnlockSlotTargetResolver; // 등록/해제 시 같은 델리게이트 인스턴스를 써야 하므로 보관
    private System.Func<RectTransform> m_reinforceShipManageTargetResolver;

    // 이 패널 좌측 경계 기준 카메라 viewport 열림 폭
    private float m_openCameraWidth;
    private bool m_isViewportOpen = false;

    // 카메라 rect(viewport)가 축소되는 동안 그 바깥 영역(경계면 3D 잔상)을 가리는 배경 — 이 패널의 첫 자식으로 생성
    private RectTransform m_cameraViewportBgRect;
    private Image m_cameraViewportBgImage;

    // 닫힐 때 카메라가 복귀할 rect(x, width) — 기본은 풀스크린(0,1)이지만, UIFleetStandoffView처럼 좌우 분할 화면 위에서
    // 열렸을 경우 그 화면이 원하는 절반 rect로 복귀해야 하므로 활성 중일 때만 재정의 가능하게 함
    private System.Func<Rect> m_closedCameraRectProvider = null;
    public void SetClosedCameraRectProvider(System.Func<Rect> provider) { m_closedCameraRectProvider = provider; }

    private Rect GetClosedCameraRect()
    {
        return m_closedCameraRectProvider != null ? m_closedCameraRectProvider() : new Rect(0f, 0f, 1f, 1f);
    }

    public override void InitializeUIPanel()
    {
        m_canvasGroup = GetComponent<CanvasGroup>();
        if (m_canvasGroup == null)
            m_canvasGroup = gameObject.AddComponent<CanvasGroup>();

        if (m_placedShipsScrollView != null)
            m_placedShipsScrollView.onItemBind = OnPlacedShipItemBind;
        if (m_statsScrollView != null)
            m_statsScrollView.onItemBind = OnStatsItemBind;

        EventManager.Subscribe_CommanderLevelChanged(OnCommanderLevelChanged);
        EventManager.Subscribe_ArchetypeUpgradeChanged(OnArchetypeUpgradeChanged);
        EventManager.Subscribe_MyFleetStateChanged(OnMyFleetStateChanged);

        if (m_beamModuleIcons != null) m_beamModuleIcons.SetOnIconClicked(i => OnModuleIconClicked(EModuleType.beam, i));
        if (m_missileModuleIcons != null) m_missileModuleIcons.SetOnIconClicked(i => OnModuleIconClicked(EModuleType.missile, i));
        if (m_hangarModuleIcons != null) m_hangarModuleIcons.SetOnIconClicked(i => OnModuleIconClicked(EModuleType.hangar, i));
        if (m_etcModuleIcons != null) m_etcModuleIcons.SetOnIconClicked(OnEtcModuleIconClicked);

        // 한 번 세팅되면 바뀌지 않는 정적 라벨 — 패널 초기화 시점에 1회만 처리
        if (m_placedShipsTitleText != null)
            CommonUtility.SetUILocText(m_placedShipsTitleText, "UIFleet_PlacedShipsTitle");
        if (m_statsTitleText != null)
            CommonUtility.SetUILocText(m_statsTitleText, "UIFleet_StatsTitle");
        if (m_modulesTitleText != null)
            CommonUtility.SetUILocText(m_modulesTitleText, "UIFleet_ModulesTitle");
        if (m_fleetManagementText != null)
            CommonUtility.SetUILocText(m_fleetManagementText, "FleetManagement");
        if (m_enemyFleetManagementText != null)
            CommonUtility.SetUILocText(m_enemyFleetManagementText, "UIFleet_EnemyFleetTitle");

        m_hullUnlockSlotTargetResolver = ResolveHullUnlockSlotSelectButton;
        TutorialManager.Instance.RegisterDynamicTarget(TutorialManager.DYNAMIC_TARGET_HULL_UNLOCK_SLOT_SELECT_BUTTON, m_hullUnlockSlotTargetResolver);
        m_reinforceShipManageTargetResolver = ResolveReinforceShipManageButton;
        TutorialManager.Instance.RegisterDynamicTarget(TutorialManager.DYNAMIC_TARGET_REINFORCE_SHIP_MANAGE_BUTTON, m_reinforceShipManageTargetResolver);

        m_openCameraWidth = ComputeOpenCameraWidth();
        //CreateCameraViewportBackground();
        ApplyViewportImmediate(open: false);
    }

    private void OnDestroy()
    {
        EventManager.Unsubscribe_CommanderLevelChanged(OnCommanderLevelChanged);
        EventManager.Unsubscribe_ArchetypeUpgradeChanged(OnArchetypeUpgradeChanged);
        EventManager.Unsubscribe_MyFleetStateChanged(OnMyFleetStateChanged);

        TutorialManager tutorialManager = TutorialManager.Instance; // 종료 중이면 null
        if (tutorialManager != null)
        {
            tutorialManager.UnregisterDynamicTarget(TutorialManager.DYNAMIC_TARGET_HULL_UNLOCK_SLOT_SELECT_BUTTON, m_hullUnlockSlotTargetResolver);
            tutorialManager.UnregisterDynamicTarget(TutorialManager.DYNAMIC_TARGET_REINFORCE_SHIP_MANAGE_BUTTON, m_reinforceShipManageTargetResolver);
        }
    }

    // 함선 언락 튜토리얼 대상 슬롯 행의 함체 선택 버튼 rect — 행이 아직 바인딩 전이면 null(다음 프레임 재시도)
    private RectTransform ResolveHullUnlockSlotSelectButton()
    {
        UIPlacedShipRow row = FindPlacedShipRowForTutorial(TutorialManager.Instance.GetHullUnlockSlotIndex());
        if (row == null) return null;
        return row.GetShipTypeSelectButtonRect();
    }

    // 모듈 강화 튜토리얼 대상 함선 행의 관리 버튼 rect
    private RectTransform ResolveReinforceShipManageButton()
    {
        UIPlacedShipRow row = FindPlacedShipRowForTutorial(TutorialManager.Instance.GetReinforceFleetSlotIndex());
        if (row == null) return null;
        return row.GetManageButtonRect();
    }

    // 슬롯 행이 보이도록 스크롤한 뒤 그 행을 찾아 돌려줌
    private UIPlacedShipRow FindPlacedShipRowForTutorial(int slotIndex)
    {
        if (m_placedShipsScrollView == null) return null;

        m_placedShipsScrollView.EnsureVisible(slotIndex);

        UIPlacedShipRow result = null;
        m_placedShipsScrollView.ForEachVisibleItem((dataIndex, rowObject) =>
        {
            if (dataIndex != slotIndex) return;
            result = rowObject.GetComponent<UIPlacedShipRow>();
        });
        return result;
    }

    // 함대편성 UI가 열려있는 도중 전투가 시작/종료되면 함체 교체 버튼 활성 상태를 즉시 갱신
    private void OnMyFleetStateChanged(EUnitState state)
    {
        if (gameObject.activeInHierarchy == false) return;
        RefreshFleetComposition();
    }

    public override void OnShowUIPanel()
    {
        // OpenForFleet가 미리 세팅해둔 요청이 있으면 그 함대/모드로, 없으면(FLEET 진입 버튼 등 일반 경로) 항상 내 함대 편집 모드가 기본값
        if (m_hasPendingOpenRequest == true)
        {
            m_targetFleet = m_pendingTargetFleet;
            m_isReadOnlyMode = m_pendingIsReadOnly;
            m_hasPendingOpenRequest = false;
        }
        else
        {
            m_targetFleet = ObjectManager.Instance.GetMyFleet();
            m_isReadOnlyMode = false;
        }

        // 이 패널이 열려있는 동안엔 3D에서 다른 내 함선을 클릭해도 그 함선으로 선택이 갱신되어야 함 —
        // UIPanelSpace는 자기가 하이드된 동안 이 이벤트 구독을 끊으므로, 여기서 이 패널이 열려있는 동안만 직접 구독
        EventManager.Subscribe_SpaceShipSelected(OnShipSelectedWhileOpen);

        // 읽기전용(적 함대 열람)은 카메라를 전혀 건드리지 않음 — 호출부(UIFleetStandoffView)가 이미 구성해둔
        // 좌우 분할 상태(적 카메라 좌측/내 카메라 우측)를 그대로 두고 이 패널만 우측에 겹쳐 뜨게 함
        if (m_isReadOnlyMode == true)
        {
            m_canvasGroup.alpha = 1f;
            m_canvasGroup.blocksRaycasts = true;
            RefreshFleetComposition();
            SyncShipSelectionOnOpen();
            return;
        }

        // 카메라 viewport 축소 애니메이션이 끝나기 전엔 내용을 가려둠 — RevealAfterViewportAnimation()에서 복원
        m_canvasGroup.alpha = 0f;
        m_canvasGroup.blocksRaycasts = false;

        // 편집 모드(내 함대)로 열릴 때만 카메라가 내 함대를 보도록 리셋 — 읽기전용(적 함대 열람)은 위에서 이미 return되어 여기 오지 않음
        CameraController.Instance.SetTargetOfCameraController(m_targetFleet.transform);

        RefreshFleetComposition();
        StartViewportAnimation(open: true);
    }

    public override void OnHideUIPanel()
    {
        EventManager.Unsubscribe_SpaceShipSelected(OnShipSelectedWhileOpen);
        ClearSelectedShipOutline();
        if (m_hullPicker != null)
            m_hullPicker.Close();
        if (m_shipLoadoutEditor != null)
            m_shipLoadoutEditor.Close();
        StartViewportAnimation(open: false);
    }

    // 패널이 닫혀도 선택된 함선의 3D 아웃라인은 자동으로 꺼지지 않음(빈 공간 클릭 등 별도 이벤트가 있어야 꺼짐) —
    // 패널을 닫는 시점엔 그 선택 자체가 더 이상 유효하지 않으므로 여기서 직접 꺼준다
    private void ClearSelectedShipOutline()
    {
        if (m_selectedSlotIndex < 0) return;

        SpaceFleet syncFleet = m_isReadOnlyMode == true ? m_targetFleet : ObjectManager.Instance.GetMyFleet();
        if (syncFleet == null) return;

        SpaceShip ship = syncFleet.m_ships.Find(s => s != null && s.m_shipInfo.positionIndex == m_selectedSlotIndex);
        if (ship != null)
            ship.SetShipSelected(false);
    }

    // 3D 함선 클릭은 CameraController.HandleModuleSelection이 내 함대 소속이 아니면 애초에 이 이벤트를 발행하지 않으므로 항상 내 함대 기준 —
    // 패널이 직전에 적 함대 읽기전용 모드였더라도 여기서 내 함대 편집 모드로 되돌림
    private void OnShipSelectedWhileOpen(SpaceShip ship)
    {
        if (ship == null || ship.m_ownerFleet == null) return;
        // OnPlacedShipRowClickedFromUI(SyncShipSelectionOnOpen 등)가 읽기전용 모드에서 적 함선으로도 이 이벤트를 재발행하므로,
        // "3D 클릭은 항상 내 함대"라는 가정이 깨짐 — 실제로 내 함대 소속일 때만 편집 모드로 강제 전환
        if (ObjectManager.Instance.IsEnemyOfMyTeam(ship.m_ownerFleet) == true) return;

        SwitchTargetFleet(ObjectManager.Instance.GetMyFleet(), isReadOnly: false);
        SelectPlacedShipByPositionIndex(ship.m_shipInfo.positionIndex);
    }

    // 외부 진입점 — 적 함대(읽기전용) 또는 내 함대를 명시적으로 지정해 이 패널을 연다. UIFleetStandoffView가 좌측 적 함선 클릭 시 사용
    public void OpenForFleet(SpaceFleet fleet, bool isReadOnly, int selectedPositionIndex)
    {
        m_pendingTargetFleet = fleet;
        m_pendingIsReadOnly = isReadOnly;
        m_hasPendingOpenRequest = true;

        // 이미 열려있으면 ShowPanel이 OnShowUIPanel을 다시 호출하지 않아 위 pending 요청이 소비되지 않으므로 직접 전환
        bool wasAlreadyOpen = UIManager.Instance.GetCurrentActivePanelName() == panelName;

        // 읽기전용(적 함대 열람)은 대치 화면(UIPanelPrepareBattle) 위에 겹쳐 열림 — 그 아래 3D 좌우 분할뷰(적 카메라)가
        // 계속 보여야 하므로 일반 ShowPanel(이전 top을 가림) 대신 겹쳐 push하는 전용 API 사용
        if (isReadOnly == true)
            UIManager.Instance.ShowPanelOverlappingCurrent(panelName);
        else
            UIManager.Instance.ShowPanel(panelName);

        if (wasAlreadyOpen == true)
        {
            m_hasPendingOpenRequest = false;
            SwitchTargetFleet(fleet, isReadOnly);
        }

        SelectPlacedShipByPositionIndex(selectedPositionIndex);

        // isReadOnly(적 함대 열람)일 때만 여기서 3D 아웃라인을 동기화 — SpaceShipSelected 이벤트를 발행해도
        // OnShipSelectedWhileOpen이 적 함대 소속이면 바로 return하므로 재귀 호출 걱정 없음.
        // 내 함대(isReadOnly=false)는 이 진입점 자체가 이미 OnShipSelectedWhileOpen 등 그 이벤트의 구독 콜백 안에서
        // 호출되는 경우가 있어, 여기서 다시 이벤트를 발행하면 무한루프가 됨
        if (isReadOnly == true)
            Sync3DShipOutlineSelection(selectedPositionIndex);
    }

    private void SwitchTargetFleet(SpaceFleet fleet, bool isReadOnly)
    {
        // 함대/모드가 실제로는 안 바뀌는 호출(OnShipSelectedWhileOpen이 SpaceShipSelected 이벤트로 되먹임되는 경우 등)까지
        // 매번 RefreshFleetComposition을 다시 돌리면 스크롤 위치가 리셋되고 행이 움찔거림 — 실제 전환일 때만 재구성
        bool isSameTarget = m_targetFleet == fleet && m_isReadOnlyMode == isReadOnly;

        m_targetFleet = fleet;
        m_isReadOnlyMode = isReadOnly;

        // 읽기전용 -> 편집 모드로 전환되면 카메라를 확장해야 함(이미 열려있으면 StartViewportAnimation 내부 가드로 no-op).
        // 편집 -> 읽기전용 전환은 이미 확장돼 있던 카메라를 그대로 둬도 무방해 별도 축소 처리는 하지 않음
        if (isReadOnly == false)
            StartViewportAnimation(open: true);

        if (isSameTarget == true) return;

        RefreshFleetComposition();
    }

    // 애니메이션 종료 직후 호출 — 내용 노출 + 애니메이션 도중 바뀐 사이즈 기준으로 레이아웃 재계산
    private void RevealAfterViewportAnimation()
    {
        m_canvasGroup.alpha = 1f;
        m_canvasGroup.blocksRaycasts = true;

        // OnShowUIPanel()에서 alpha==0(안 보이는 상태)일 때 이미 RefreshFleetComposition()으로 스크롤뷰까지
        // 전부 빌드해둠 — 여기서 또 호출하면 화면에 보이는 상태로 재-Initialize/재바인딩이 일어나 타입선택 버튼 등이 움찔거림
        SyncShipSelectionOnOpen();
    }

    // 패널이 열릴 때마다 항상 호출 — 3D 아웃라인은 패널이 닫히는 동안 꺼진 채로 남으므로(m_selectedSlotIndex는 그대로 유지),
    // "이미 선택돼 있으니 건너뛴다"는 판단을 하면 안 되고 매번 현재 선택 슬롯(없으면 0번=기함)을 3D에 재동기화해야 함.
    // 3D 함선 클릭으로 진입한 경우 OnShowUIPanel 직후 SelectPlacedShipByPositionIndex가 이미 m_selectedSlotIndex를 실제 클릭한 함선으로
    // 갱신해두므로, 여기선 그 값을 그대로 다시 선택해 재확인하는 셈이라 문제 없음
    private void SyncShipSelectionOnOpen()
    {
        List<PlacedShipView> placedShips = GetCurrentPlacedShips();
        if (placedShips.Count == 0) return;

        bool hasValidSelection = m_selectedSlotIndex >= 0 && m_selectedSlotIndex < placedShips.Count && IsShipDestroyedThisRun(m_selectedSlotIndex) == false;
        int index = hasValidSelection == true ? m_selectedSlotIndex : FindLowestSelectableSlotIndex(placedShips);
        if (index < 0) return; // 선택 가능한(파괴되지 않은) 함선이 하나도 없음 — 기존 상태 유지

        OnPlacedShipRowClickedFromUI(index, placedShips[index].hullSubType);
    }

    // 특정 함선을 지정할 수 없는 진입(패널을 그냥 다시 열 때 등)의 기본 선택 대상 — 파괴되지 않은 가장 낮은 인덱스
    private int FindLowestSelectableSlotIndex(List<PlacedShipView> placedShips)
    {
        for (int i = 0; i < placedShips.Count; i++)
        {
            if (string.IsNullOrEmpty(placedShips[i].hullSubType) == true) continue; // 빈 슬롯은 선택 대상 아님
            if (IsShipDestroyedThisRun(i) == false) return i;
        }
        return -1;
    }

    // 이 패널 좌측 경계의 실제 스크린 좌표 기준으로 카메라 viewport 비율 계산
    // Screen Space - Overlay 캔버스는 world 좌표가 곧 스크린 픽셀 좌표와 1:1이라
    // CanvasScaler 스케일팩터/레퍼런스 해상도와 무관하게 항상 정확한 비율이 나옴
    private float ComputeOpenCameraWidth()
    {
        RectTransform rt = GetComponent<RectTransform>();
        if (rt == null) return 1f;

        Vector3[] corners = new Vector3[4];
        rt.GetWorldCorners(corners);
        float leftEdgeScreenX = corners[0].x;

        return Mathf.Clamp01(leftEdgeScreenX / Screen.width);
    }

    // 패널 콘텐츠보다 먼저(가장 아래) 그려지도록 이 패널의 첫 자식으로 생성
    private void CreateCameraViewportBackground()
    {
        GameObject bgObj = new GameObject("CameraViewportBg");
        m_cameraViewportBgRect = bgObj.AddComponent<RectTransform>();
        bgObj.AddComponent<CanvasRenderer>();
        m_cameraViewportBgImage = bgObj.AddComponent<Image>();
        m_cameraViewportBgImage.color = Color.black;
        m_cameraViewportBgImage.raycastTarget = false;

        m_cameraViewportBgRect.SetParent(transform, false);
        m_cameraViewportBgRect.SetAsFirstSibling();
        m_cameraViewportBgRect.anchorMin = new Vector2(1f, 0f);
        m_cameraViewportBgRect.anchorMax = Vector2.one;
        m_cameraViewportBgRect.offsetMin = Vector2.zero;
        m_cameraViewportBgRect.offsetMax = Vector2.zero;

        bgObj.SetActive(false);
    }

    // 카메라 rect width에 맞춰 배경이 덮는 영역(camWidth ~ 1)을 갱신
    private void UpdateCameraViewportBackground(float camWidth)
    {
        if (m_cameraViewportBgRect == null) return;

        if (camWidth >= 1f)
        {
            m_cameraViewportBgRect.gameObject.SetActive(false);
            return;
        }

        m_cameraViewportBgRect.gameObject.SetActive(true);
        Vector2 anchorMin = m_cameraViewportBgRect.anchorMin;
        anchorMin.x = camWidth;
        m_cameraViewportBgRect.anchorMin = anchorMin;
    }

    // open=true: 좌측 카메라를 축소해 이 패널에 자리를 내줌 / false: 원래 rect(기본 풀스크린)로 복귀
    private void StartViewportAnimation(bool open)
    {
        if (open == m_isViewportOpen) return;
        m_isViewportOpen = open;

        Rect closedRect = GetClosedCameraRect();
        float targetX = open ? 0f : closedRect.x;
        float targetWidth = open ? m_openCameraWidth : closedRect.width;

        // 닫힘 목표가 풀스크린이 아니면(대치 화면 등) 카메라 우측을 덮는 로비 전용 배경 오버레이는 의미가 없으므로 끔
        bool useLobbyBackground = m_closedCameraRectProvider == null;
        if (useLobbyBackground == false)
            UpdateCameraViewportBackground(1f);

        CameraController.Instance.AnimateViewportRect(targetX, targetWidth, m_animDuration,
            onProgress: (x, width) => { if (useLobbyBackground == true) UpdateCameraViewportBackground(width); },
            onComplete: () =>
            {
                if (useLobbyBackground == false && open == false)
                    UpdateCameraViewportBackground(1f);
                if (open == true)
                    RevealAfterViewportAnimation();
            });
    }

    // 애니메이션 없이 즉시 카메라 rect를 적용 — 초기화 시점, 그리고 외부 진입점(UIFleetStandoffView 등)이
    // 자기 화면을 닫는 도중이라 카메라 rect provider가 곧 해제될 예정일 때 경쟁 상태를 피하기 위해 사용
    private void ApplyViewportImmediate(bool open)
    {
        Rect closedRect = GetClosedCameraRect();
        float targetX = open ? 0f : closedRect.x;
        float targetWidth = open ? m_openCameraWidth : closedRect.width;

        CameraController.Instance.SetViewportRect(targetX, targetWidth);
        UpdateCameraViewportBackground(m_closedCameraRectProvider == null ? targetWidth : 1f);
        EventManager.TriggerCameraViewportChanged(open ? 1f : 0f);
    }

    // 외부 진입점(UIFleetStandoffView 등)이 이 패널이 열려있으면 즉시(애니메이션 없이) 닫음 —
    // 자기 화면 자체를 닫는 도중이라 카메라 rect provider가 곧 해제될 예정이므로, 애니메이션 도중 provider가 사라져
    // 잘못된 목표(풀스크린)로 튀는 경쟁 상태를 피하기 위해 애니메이션을 쓰지 않고 즉시 스냅한다
    public void CloseImmediateIfOpen()
    {
        if (UIManager.Instance.GetCurrentActivePanelName() != panelName) return;

        CameraController.Instance.StopViewportAnimation();
        m_isViewportOpen = false; // OnHideUIPanel의 StartViewportAnimation 가드에 걸려 재실행되지 않게 미리 갱신
        UIManager.Instance.HideCurrentPanel();
        ApplyViewportImmediate(open: false);
    }

    private void OnCommanderLevelChanged(int commanderLevel)
    {
        RefreshFleetComposition();
    }

    // 모듈 강화 직후 성능 칸이 새 강화 레벨로 계산되도록 다시 그림 — 강화는 로드아웃 편집 화면 위 팝업에서 일어나 이 패널이 직접 알 수 없음
    private void OnArchetypeUpgradeChanged()
    {
        RefreshFleetComposition();
    }

    public void RefreshFleetComposition()
    {
        if (m_isReadOnlyMode == false)
        {
            FleetComposition composition = DataManager.Instance.m_currentFleetComposition;
            if (composition == null) return;
            RefreshFleetStatsSummary(composition);
            if (m_tacticsToggleRow != null)
                m_tacticsToggleRow.Refresh();
        }

        SetEditOnlyUIVisible(m_isReadOnlyMode == false);
        RefreshPlacedShips();
        RefreshStats();

        RebuildAllLayouts();
    }

    // 편집 전용 UI(지휘력 요약/증가 버튼) — 읽기전용 모드(적 함대 열람)에서는 숨기고 EnemyFleetStats로 교체
    private void SetEditOnlyUIVisible(bool visible)
    {
        // FleetStats/EnemyFleetStats는 최상위(Root)를 꺼야 실제로 화면에서 사라짐 — m_fleetStatsContainer만 껐을 때
        // FleetStats 루트 자체는 계속 활성 상태로 남아있던 버그 수정
        if (m_fleetStatsRoot != null)
            m_fleetStatsRoot.gameObject.SetActive(visible);
        if (m_fleetStatsContainer != null)
            m_fleetStatsContainer.gameObject.SetActive(visible);
        if (m_enemyFleetStatsContainer != null)
            m_enemyFleetStatsContainer.gameObject.SetActive(visible == false);
    }

    // "배치 함선 1건"의 데이터 소스를 편집 모드(FleetComposition)/읽기전용 모드(SpaceFleet.m_fleetInfo)에서 공통 형태로 정규화
    private readonly struct PlacedShipView
    {
        public readonly string hullSubType;
        public readonly bool isFront;
        public readonly ModuleHullInfo modules; // 이 함선이 실제로 장착한 모듈 구성(로드아웃) — null이면 기본 장착 구성으로 대체됨
        public readonly float healthMultiplier; // Zone 적 함대 열람 시에만 1이 아님 — 내 함대 편집(FleetComposition)은 항상 1
        public readonly float attackMultiplier;
        public PlacedShipView(string hullSubType, bool isFront, ModuleHullInfo modules, float healthMultiplier = 1f, float attackMultiplier = 1f)
        {
            this.hullSubType = hullSubType;
            this.isFront = isFront;
            this.modules = modules;
            this.healthMultiplier = healthMultiplier;
            this.attackMultiplier = attackMultiplier;
        }
    }

    private List<PlacedShipView> GetCurrentPlacedShips()
    {
        List<PlacedShipView> result = new();

        if (m_isReadOnlyMode == true)
        {
            List<ShipInfo> ships = m_targetFleet != null && m_targetFleet.m_fleetInfo != null ? m_targetFleet.m_fleetInfo.ships : null;
            if (ships == null) return result;

            for (int i = 0; i < ships.Count; i++)
            {
                ModuleHullInfo modules = ships[i].hulls != null && ships[i].hulls.Count > 0 ? ships[i].hulls[0] : null;
                result.Add(new PlacedShipView(ships[i].hullSubType, ships[i].isFront, modules, ships[i].healthMultiplier, ships[i].attackMultiplier));
            }
            return result;
        }

        FleetComposition composition = DataManager.Instance.m_currentFleetComposition;
        List<FleetSlotEntry> entries = composition != null ? composition.GetPlacedShips() : null;
        if (entries == null) return result;

        for (int i = 0; i < entries.Count; i++)
            result.Add(new PlacedShipView(entries[i].hullSubType, entries[i].isFront, entries[i].modules));
        return result;
    }

    // 함선 배치/선택 등으로 컬럼 내용이 바뀔 때마다 관련 컨테이너 전체를 한 번에 리빌드
    // StatsScrollView(InfiniteScrollView)는 자체적으로 Content 크기를 관리하므로 여기서 리빌드 불필요
    private void RebuildAllLayouts()
    {
        if (m_fleetStatsContainer != null && m_fleetStatsContainer.gameObject.activeInHierarchy == true)
            LayoutRebuilder.ForceRebuildLayoutImmediate(m_fleetStatsContainer);
        LayoutRebuilder.ForceRebuildLayoutImmediate(m_columnContainer);
    }

    // 상단 — 항상 보이는 요약(지휘력 사용량/최대치) — 자원 게이지/충전 버튼은 UIPanelExplorationGrid(갤럭시뷰)로 이전됨
    private void RefreshFleetStatsSummary(FleetComposition composition)
    {
        int usedCommandPower = composition.GetUsedCommandPower();
        int maxCommandPower = composition.GetMaxCommandPower();

        string usedCommandPowerText = CommonUtility.FormatNumber(usedCommandPower);
        string maxCommandPowerText = CommonUtility.FormatNumber(maxCommandPower);

        if (m_commandPowerRow != null)
            m_commandPowerRow.SetRow("UI_CommandPower", $"{usedCommandPowerText} / {maxCommandPowerText}", rawValue: true);
    }

    private void RefreshPlacedShips()
    {
        m_placedShipsCache = GetCurrentPlacedShips();

        if (m_isReadOnlyMode == true)
        {
            // 읽기전용(적 함대)에는 잠긴 슬롯 개념이 없음 — 실제 배치된 함선 수만큼만 표시
            m_placedTotalSlotCount = m_placedShipsCache.Count;
            m_placedOpenSlotCount = m_placedShipsCache.Count;
        }
        else
        {
            // 함대 슬롯 칸 수는 고정 상한(GeneralSettings.maxFleetSlotCount) — 지휘관 레벨과 무관, 전 슬롯이 항상 열려있음(잠긴 슬롯 없음).
            // 실제 배치 가능 여부는 지휘력(CP) 체크가 담당(FleetComposition.CheckPlaceShipAt)
            int maxSlotCount = DataManager.Instance.m_dataTableConfig.gameSettings.general.maxFleetSlotCount;
            m_placedTotalSlotCount = Mathf.Max(maxSlotCount, m_placedShipsCache.Count); // 배치 수가 어떤 이유로 슬롯 수를 넘어도 표시는 유지
            m_placedOpenSlotCount = m_placedTotalSlotCount;
        }

        if (m_placedShipsScrollView != null && m_placedShipRowPrefab != null)
            m_placedShipsScrollView.Initialize(m_placedTotalSlotCount, m_placedShipRowPrefab.gameObject);
    }

    // 튜토리얼 등에서 배치된 함선 행의 함체교체 버튼/전후방 토글만 잠금(행 자체 선택 클릭은 유지) — 스크롤로 풀 재바인딩돼도
    // OnPlacedShipItemBind에서 계속 재적용되도록 플래그로 저장하고, 지금 보이는 행에도 즉시 반영
    public void SetPlacedShipRowActionsLocked(bool locked)
    {
        m_placedShipRowActionsLocked = locked;
        if (m_placedShipsScrollView == null) return;

        m_placedShipsScrollView.ForEachVisibleItem((dataIndex, rowObject) =>
        {
            UIPlacedShipRow row = rowObject.GetComponent<UIPlacedShipRow>();
            if (row != null) row.SetActionsInteractable(locked == false);
        });
    }

    // InfiniteScrollView가 dataIndex번 슬롯을 화면에 배치할 때마다 호출 — 캐시된 데이터로 실제 바인딩
    private void OnPlacedShipItemBind(int dataIndex, GameObject rowObject)
    {
        if (dataIndex < 0 || dataIndex >= m_placedTotalSlotCount) return;

        UIPlacedShipRow row = rowObject.GetComponent<UIPlacedShipRow>();
        if (row == null) return;

        // 전투 중엔 편성 자체를 못 바꾸게 함 — 함체 교체/빈 슬롯 배치 모두 막고, 전방/후방 토글만 허용
        bool isInBattle = m_targetFleet != null && m_targetFleet.m_fleetState.IsBattleState();
        System.Action<int> onTypeSelectClicked = (m_isReadOnlyMode == true || isInBattle == true) ? null : OnShipTypeSelectClicked;
        System.Action<int> onManageClicked = (m_isReadOnlyMode == true || isInBattle == true) ? null : OnPlacedShipManageClicked;

        bool isOccupied = dataIndex < m_placedShipsCache.Count && string.IsNullOrEmpty(m_placedShipsCache[dataIndex].hullSubType) == false;
        if (isOccupied == true)
        {
            PlacedShipView entry = m_placedShipsCache[dataIndex];
            System.Action<int, bool> onFrontToggled = m_isReadOnlyMode == true ? null : OnShipFrontToggled;
            bool isDestroyedThisRun = IsShipDestroyedThisRun(dataIndex);
            row.Setup(dataIndex, entry.hullSubType, entry.isFront, onFrontToggled, OnPlacedShipRowClickedFromUI, onTypeSelectClicked, showFrontToggle: m_isReadOnlyMode == false, isDestroyedThisRun: isDestroyedThisRun, onManageClicked: onManageClicked);
            row.SetSelected(dataIndex == m_selectedSlotIndex);
            if (m_placedShipRowActionsLocked == true)
                row.SetActionsInteractable(false);
        }
        else if (dataIndex < m_placedOpenSlotCount)
        {
            // 빈 슬롯도 읽기전용 모드에선 애초에 m_placedOpenSlotCount==m_placedShipsCache.Count라 이 분기에 오지 않음 — 편집 모드 전용
            row.SetEmpty(dataIndex, onTypeSelectClicked);
        }
        else
        {
            row.SetLocked(dataIndex);
        }

        LayoutRebuilder.ForceRebuildLayoutImmediate(rowObject.transform as RectTransform);
    }

    // 성능 컬럼 — 선택된 함선이 없으면 비어있음, 있으면 그 함선의 상세 스탯(팝업과 동일한 항목 구성)
    // 선택은 슬롯 인덱스로만 추적하고 함체는 매번 여기서 다시 조회 — 드래그로 그 슬롯의 함선이 교체돼도 최신 함체를 보여줌
    // InfiniteScrollView가 화면에 보이는 행만 OnStatsItemBind로 바인딩하므로, 여기서는 m_statEntries만 갱신하고 Initialize로 스크롤뷰에 개수만 알려줌
    // (Initialize가 스크롤 위치도 맨 위로 리셋해줌 — 다른 함선 선택 시 별도 리셋 코드 불필요)
    private void RefreshStats()
    {
        List<PlacedShipView> placedShips = GetCurrentPlacedShips();

        bool hasSelection = m_selectedSlotIndex >= 0 && m_selectedSlotIndex < placedShips.Count;
        ModuleData selectedHull = hasSelection
            ? DataManager.Instance.m_dataTableModule.GetModuleDataFromTable(placedShips[m_selectedSlotIndex].hullSubType)
            : null;

        if (selectedHull == null)
        {
            m_selectedSlotIndex = -1; // 빈 슬롯이거나, 함체를 못 찾으면(배치 해제 등) 선택 해제
            m_statEntries.Clear();
            RefreshModuleStatusIcons(null, null);
            if (m_statsScrollView != null && m_statsRowPrefab != null)
                m_statsScrollView.Initialize(0, m_statsRowPrefab.gameObject);
            return;
        }

        PlacedShipView selectedShip = placedShips[m_selectedSlotIndex];
        // 읽기전용(적 함대 열람)이 아닐 때만 보상카드 지속버프 반영 — ObjectManager.SpawnFleetFromPreset()의 team/source 판정과 동일한 기준
        RewardCardSessionState applyBuffs = m_isReadOnlyMode == false ? ObjectManager.Instance.m_rewardCardSessionState : null;
        // 아키타입 강화 레벨도 같은 기준 — 내 함대일 때만 반영(적 함대는 강화 없음)
        string upgradeArchetype = m_isReadOnlyMode == false ? selectedHull.hullArchetype : null;
        m_statEntries = ShipStatGaugeBuilder.Build(selectedHull, selectedShip.modules, selectedShip.healthMultiplier, selectedShip.attackMultiplier, applyBuffs, upgradeArchetype: upgradeArchetype);
        RefreshModuleStatusIcons(selectedShip.hullSubType, selectedShip.modules);

        // 존런 진행 중인 내 함대는 체력/실드 게이지를 정적 최대치가 아니라 3D 씬의 실제 현재값(현재/최대)으로 덮어씀
        if (m_isReadOnlyMode == false && ObjectManager.Instance.IsExplorationRunActive() == true)
            OverlayCurrentHealthAndShield(m_selectedSlotIndex);

        if (m_statsScrollView != null && m_statsRowPrefab != null)
            m_statsScrollView.Initialize(m_statEntries.Count, m_statsRowPrefab.gameObject);
    }

    // 성능 컬럼 상단 모듈 현황 아이콘(빔/미사일/격납고/etc) — hullSubType이 없으면(선택 해제) 전체 숨김
    private void RefreshModuleStatusIcons(string hullSubType, ModuleHullInfo actualModules)
    {
        if (string.IsNullOrEmpty(hullSubType) == true)
        {
            if (m_beamModuleIcons != null) m_beamModuleIcons.Clear();
            if (m_missileModuleIcons != null) m_missileModuleIcons.Clear();
            if (m_hangarModuleIcons != null) m_hangarModuleIcons.Clear();
            if (m_etcModuleIcons != null) m_etcModuleIcons.Clear();
            return;
        }

        int[] maxSlots = FleetComposition.ParseMaxSlotsFromHullSubType(hullSubType); // [beam, missile, hangar, shield, interceptor]
        int maxModuleSlots = DataManager.Instance.m_dataTableConfig.gameSettings.shipStatFormula.maxModuleSlots;

        // 전투 중/읽기전용(적 함대 열람)이면 아이콘은 보이되 클릭 불가 — OnPlacedShipItemBind의 onManageClicked 계산과 동일 조건
        bool isInBattle = m_targetFleet != null && m_targetFleet.m_fleetState.IsBattleState();
        bool clickable = m_isReadOnlyMode == false && isInBattle == false;

        List<ModuleInfo> beamList = actualModules != null ? actualModules.beams : null;
        List<ModuleInfo> missileList = actualModules != null ? actualModules.missiles : null;
        List<ModuleInfo> hangarList = actualModules != null ? actualModules.hangars : null;

        if (m_beamModuleIcons != null)
            m_beamModuleIcons.SetStatus(BuildSupportedFlags(maxModuleSlots, maxSlots[0]), BuildInstalledFlags(maxModuleSlots, beamList), BuildTierValues(maxModuleSlots, beamList), clickable);
        if (m_missileModuleIcons != null)
            m_missileModuleIcons.SetStatus(BuildSupportedFlags(maxModuleSlots, maxSlots[1]), BuildInstalledFlags(maxModuleSlots, missileList), BuildTierValues(maxModuleSlots, missileList), clickable);
        if (m_hangarModuleIcons != null)
            m_hangarModuleIcons.SetStatus(BuildSupportedFlags(maxModuleSlots, maxSlots[2]), BuildInstalledFlags(maxModuleSlots, hangarList), BuildTierValues(maxModuleSlots, hangarList), clickable);

        if (m_etcModuleIcons != null)
        {
            string shieldSubType = actualModules != null ? actualModules.shieldModuleSubType : null;
            string interceptorSubType = actualModules != null ? actualModules.interceptorModuleSubType : null;
            bool[] etcSupported = { maxSlots[3] > 0, maxSlots[4] > 0 };
            bool[] etcInstalled =
            {
                string.IsNullOrEmpty(shieldSubType) == false,
                string.IsNullOrEmpty(interceptorSubType) == false,
            };
            int[] etcTiers =
            {
                string.IsNullOrEmpty(shieldSubType) == false ? CommonUtility.ParseTier(shieldSubType) : 0,
                string.IsNullOrEmpty(interceptorSubType) == false ? CommonUtility.ParseTier(interceptorSubType) : 0,
            };
            m_etcModuleIcons.SetStatus(etcSupported, etcInstalled, etcTiers, clickable);
        }
    }

    // etc 줄은 실드(인덱스0)/요격체(인덱스1) — 둘 다 슬롯 인덱스는 항상 0
    private void OnEtcModuleIconClicked(int iconIndex)
    {
        EModuleType moduleType = iconIndex == 0 ? EModuleType.shield : EModuleType.interceptor;
        OnModuleIconClicked(moduleType, 0);
    }

    // 모듈 현황 아이콘 클릭 — Ship Loadout 화면을 열면서 그 슬롯만 선택(모듈 강화는 더 이상 이 화면이 아니라 업적포인트 기반 아키타입 레벨업(M6)이 담당)
    private void OnModuleIconClicked(EModuleType moduleType, int categorySlotIndex)
    {
        if (m_isReadOnlyMode == true || m_shipLoadoutEditor == null || m_selectedSlotIndex < 0) return;
        bool isInBattle = m_targetFleet != null && m_targetFleet.m_fleetState.IsBattleState();
        if (isInBattle == true) return;

        List<PlacedShipView> placedShips = GetCurrentPlacedShips();
        if (m_selectedSlotIndex >= placedShips.Count) return;

        bool isInstalled = IsModuleInstalledAtSlot(placedShips[m_selectedSlotIndex].modules, moduleType, categorySlotIndex);
        if (isInstalled == false)
            SelectShipForLoadout(m_selectedSlotIndex);
        m_shipLoadoutEditor.OpenAndSelectSlot(m_selectedSlotIndex, moduleType, categorySlotIndex, OnShipLoadoutChanged);
    }

    private bool IsModuleInstalledAtSlot(ModuleHullInfo modules, EModuleType moduleType, int categorySlotIndex)
    {
        if (modules == null) return false;
        if (moduleType == EModuleType.shield) return string.IsNullOrEmpty(modules.shieldModuleSubType) == false;
        if (moduleType == EModuleType.interceptor) return string.IsNullOrEmpty(modules.interceptorModuleSubType) == false;

        List<ModuleInfo> list = moduleType == EModuleType.beam ? modules.beams : moduleType == EModuleType.missile ? modules.missiles : modules.hangars;
        if (list == null) return false;

        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].slotIndex == categorySlotIndex) return true;
        }
        return false;
    }

    // 슬롯 인덱스 0..supportedCount-1까지 true — length는 프리팹에 미리 배치된 카테고리별 최대 칸 수(maxModuleSlots)
    private static bool[] BuildSupportedFlags(int length, int supportedCount)
    {
        bool[] result = new bool[length];
        for (int i = 0; i < length; i++)
            result[i] = i < supportedCount;
        return result;
    }

    // ModuleHullInfo의 슬롯별 엔트리 리스트(장착된 슬롯만 포함)를 슬롯 인덱스 기준 bool 배열로 변환
    private static bool[] BuildInstalledFlags(int length, List<ModuleInfo> modules)
    {
        bool[] result = new bool[length];
        if (modules == null) return result;

        for (int i = 0; i < modules.Count; i++)
        {
            int slotIndex = modules[i].slotIndex;
            if (slotIndex >= 0 && slotIndex < length)
                result[slotIndex] = true;
        }
        return result;
    }

    // ModuleHullInfo의 슬롯별 엔트리 리스트를 슬롯 인덱스 기준 티어 배열로 변환 — 미장착 슬롯은 0
    private static int[] BuildTierValues(int length, List<ModuleInfo> modules)
    {
        int[] result = new int[length];
        if (modules == null) return result;

        for (int i = 0; i < modules.Count; i++)
        {
            int slotIndex = modules[i].slotIndex;
            if (slotIndex >= 0 && slotIndex < length)
                result[slotIndex] = CommonUtility.ParseTier(modules[i].moduleSubType);
        }
        return result;
    }

    // 존런 진행 중 + 편집 모드일 때만 의미 있음 — 읽기전용(적 함대 열람)엔 해당 없음
    private bool IsShipDestroyedThisRun(int positionIndex)
    {
        if (m_isReadOnlyMode == true) return false;
        if (ObjectManager.Instance.IsExplorationRunActive() == false) return false;

        SpaceFleet myFleet = ObjectManager.Instance.GetMyFleet();
        SpaceShip ship = myFleet != null ? myFleet.m_ships.Find(s => s != null && s.m_shipInfo.positionIndex == positionIndex) : null;
        return ship == null || ship.IsAlive() == false;
    }

    // m_statEntries의 Health/Shield Gauge 항목을 "현재/최대" 텍스트로 교체 — 3D 씬에 해당 함선이 없으면(파괴/미스폰) 원본 유지
    private void OverlayCurrentHealthAndShield(int positionIndex)
    {
        SpaceFleet myFleet = ObjectManager.Instance.GetMyFleet();
        SpaceShip ship = myFleet != null ? myFleet.m_ships.Find(s => s != null && s.m_shipInfo.positionIndex == positionIndex) : null;
        if (ship == null || ship.m_moduleHulls.Count == 0) return;

        ModuleHull hull = ship.m_moduleHulls[0];
        string healthLabel = LocalizationManager.Instance.Get("UIFleet_Stats_Health");
        OverwriteStatEntryAsCurrentMax(healthLabel, hull.m_health, hull.m_healthMax);

        if (hull.m_shield != null && hull.m_shield.IsEquipped() == true)
        {
            string shieldLabel = LocalizationManager.Instance.Get("UIFleet_Stats_ShieldGauge");
            OverwriteStatEntryAsCurrentMax(shieldLabel, hull.m_shield.GetGauge(), hull.m_shield.GetGaugeMax());
        }
    }

    private void OverwriteStatEntryAsCurrentMax(string label, float current, float max)
    {
        for (int i = 0; i < m_statEntries.Count; i++)
        {
            if (m_statEntries[i].label != label) continue;

            ShipStatRowEntry entry = m_statEntries[i];
            entry.isNumericValue = false;
            entry.rawValueText = $"{current:F0} / {max:F0}";
            m_statEntries[i] = entry;
            break;
        }
    }

    // InfiniteScrollView가 dataIndex번 스탯 행을 화면에 배치할 때마다 호출 — 캐시된 m_statEntries로 바인딩
    private void OnStatsItemBind(int dataIndex, GameObject rowObject)
    {
        if (dataIndex < 0 || dataIndex >= m_statEntries.Count) return;

        UIStatRow row = rowObject.GetComponent<UIStatRow>();
        if (row == null) return;

        ShipStatRowEntry entry = m_statEntries[dataIndex];
        if (entry.isNumericValue == true)
            row.SetStatRow(entry.label, entry.value, buffDiffText: entry.buffDiffText);
        else
            row.SetValueOnly(entry.label, entry.rawValueText, buffDiffText: entry.buffDiffText);
    }

    // 배치 행의 관리 버튼 — 그 행을 선택 상태로 만들고(성능 컬럼/3D 아웃라인 동기화) 로드아웃 편집 화면(UIShipLoadoutEditorView)을 바로 염
    private void OnPlacedShipManageClicked(int index)
    {
        if (m_isReadOnlyMode == true || m_shipLoadoutEditor == null) return;

        SelectShipForLoadout(index);
        m_shipLoadoutEditor.Open(index, OnShipLoadoutChanged);
    }

    // Ship Loadout을 열기 전에 편집 대상 함선을 배치 행에서 선택한 것과 동일하게 선택 처리
    private void SelectShipForLoadout(int index)
    {
        List<PlacedShipView> placedShips = GetCurrentPlacedShips();
        string hullSubType = index < placedShips.Count ? placedShips[index].hullSubType : null;
        OnPlacedShipRowClickedFromUI(index, hullSubType);
    }

    // 로드아웃 편집(Confirm) 성공 시 호출 — 지휘력 요약/성능 컬럼 갱신 + 이미 스폰된 3D 함선도 바뀐 모듈 반영해서 재생성
    // (FleetComposition 데이터는 이미 최신이지만, 3D 오브젝트는 스폰 시점 스탯을 그대로 들고 있어 별도로 다시 스폰해줘야 함)
    private void OnShipLoadoutChanged()
    {
        RefreshFleetComposition();

        if (m_isReadOnlyMode == true || m_selectedSlotIndex < 0) return;
        FleetComposition composition = DataManager.Instance.m_currentFleetComposition;
        if (composition == null) return;

        List<FleetSlotEntry> placedShips = composition.GetPlacedShips();
        if (m_selectedSlotIndex >= placedShips.Count) return;

        FleetSlotEntry entry = placedShips[m_selectedSlotIndex];
        ObjectManager.Instance.ReplaceMyFleetShipAt(m_selectedSlotIndex, entry.hullSubType, entry.isFront, entry.modules);

        // 전술 토글 버튼은 실제 3D 함선의 모듈/스탯을 보고 활성 여부를 정하므로, 재스폰이 끝난 뒤에 다시 갱신
        if (m_tacticsToggleRow != null)
            m_tacticsToggleRow.Refresh();
    }

    // 선택 가능한 함체 목록 — 아키타입당 1개(레벨1 행)만 대표로 노출. CSV에는 M6 레벨업용으로 아키타입당 레벨1~10행이 전부 있어서
    // 중복 없이 거르지 않으면 같은 함체가 10번씩 나열됨(레벨 자체는 선택과 무관 — 배치 후 M6 레벨업으로 별도 성장)
    // 티어1~3은 무조건, 티어4+는 잠김 상태로 표시(UIHullPickerView가 unlockAchievementPointCost 기준으로 잠금/언락 버튼 처리)
    // M7(아키타입 1척 제한) 대상 함체도 목록에서 빼지 않고 그대로 노출 — UIHullPickerView가 "배치됨" 표시만 함(ComputeArchetypesUsedByOtherSlots 참고)
    private List<ModuleData> ComputeUnlockedHulls()
    {
        List<ModuleData> allHulls = DataManager.Instance.m_dataTableModule.HullModules.modules;
        Dictionary<string, ModuleData> bestByArchetype = new();
        List<ModuleData> legacyHulls = new(); // hullArchetype 데이터가 없는 구 포맷 행은 방어적으로 그대로 노출

        for (int i = 0; i < allHulls.Count; i++)
        {
            ModuleData hull = allHulls[i];
            if (hull.isEnemyOnly == true) continue; // 적 전용 hull은 플레이어 선택 목록에서 제외

            if (string.IsNullOrEmpty(hull.hullArchetype) == true)
            {
                legacyHulls.Add(hull);
                continue;
            }

            bool hasExisting = bestByArchetype.TryGetValue(hull.hullArchetype, out ModuleData existing);
            if (hasExisting == false || ParseHullLevelSuffix(hull.moduleSubType) < ParseHullLevelSuffix(existing.moduleSubType))
                bestByArchetype[hull.hullArchetype] = hull;
        }

        List<ModuleData> result = new List<ModuleData>(legacyHulls);
        result.AddRange(bestByArchetype.Values);
        return result;
    }

    // index를 제외한 다른 슬롯들이 이미 사용 중인 아키타입 집합 — M7 제한의 기준(그 슬롯 자신의 현재 함체는 제외해야 "그대로 유지" 선택이 막히지 않음)
    private HashSet<string> ComputeArchetypesUsedByOtherSlots(List<PlacedShipView> placedShips, int excludeIndex)
    {
        HashSet<string> result = new();
        for (int i = 0; i < placedShips.Count; i++)
        {
            if (i == excludeIndex) continue;
            if (string.IsNullOrEmpty(placedShips[i].hullSubType) == true) continue;

            ModuleData hull = DataManager.Instance.m_dataTableModule.GetModuleDataFromTable(placedShips[i].hullSubType);
            if (hull != null && string.IsNullOrEmpty(hull.hullArchetype) == false)
                result.Add(hull.hullArchetype);
        }
        return result;
    }

    // hull_{tier}_{archetype}_{level} 형식의 마지막 토큰(레벨)만 파싱 — 형식이 다르면 비교에서 밀리도록 최댓값 반환
    private static int ParseHullLevelSuffix(string hullSubType)
    {
        string[] parts = hullSubType.Split('_');
        if (parts.Length != 4) return int.MaxValue;
        return int.TryParse(parts[3], out int level) ? level : int.MaxValue;
    }

    // ── 배치된 함선 — 전방/후방 토글 ──────────────────────────────────
    private void OnShipFrontToggled(int index, bool isFront)
    {
        FleetComposition composition = DataManager.Instance.m_currentFleetComposition;
        if (composition == null) return;

        composition.SetFront(index, isFront);
        ObjectManager.Instance.SetMyFleetShipFront(index, isFront);
        NetworkManager.Instance.SetFleetShipFront(new FleetSetFrontRequest
        {
            slotIndex = index,
            isFront = isFront,
        });

        // 전방/후방 값만 바뀌고 슬롯 구성(개수/배치)은 그대로라 캐시만 갱신하면 됨 — 이 행의 토글 자체는
        // 이미 자기 시각 상태를 스스로 애니메이션 처리 중이라, 여기서 RefreshVisible()로 다시 바인딩하면
        // row.Setup() -> SetOn()이 애니메이션 없이 즉시 최종 위치로 스냅해버려 방금 시작된 슬라이드가 끊겨버림
        m_placedShipsCache = GetCurrentPlacedShips();
    }

    // ── 배치된 함선 — 행 클릭(성능 컬럼에 상세 스탯 표시) ───────────────
    private void OnPlacedShipRowClicked(int index, string hullSubType)
    {
        m_selectedSlotIndex = index;

        // 바뀌는 건 선택 테두리뿐(함체/전후방 등 실제 데이터는 그대로) — RefreshVisible()로 onItemBind를 다시 태우면
        // row.Setup()이 텍스트를 재설정하면서 타입선택 버튼의 ContentSizeFitter가 재계산되어 움찔거림.
        // 그래서 재바인딩 없이 보이는 행들의 SetSelected()만 직접 갱신
        if (m_placedShipsScrollView != null)
        {
            m_placedShipsScrollView.ForEachVisibleItem((dataIndex, rowObject) =>
            {
                UIPlacedShipRow row = rowObject.GetComponent<UIPlacedShipRow>();
                if (row != null)
                    row.SetSelected(dataIndex == m_selectedSlotIndex);
            });
        }

        // RefreshStats() 내부의 m_statsScrollView.Initialize()가 스크롤 위치도 맨 위로 리셋해줌
        RefreshStats();
    }

    // UI 행 클릭 전용 진입점 — 3D 함선에도 선택 이벤트를 재발행해 아웃라인이 동기화되게 함.
    // SelectPlacedShipByPositionIndex(3D→UI 동기화 경로)에서는 이 래퍼를 거치지 않아 이벤트 재발행 무한루프를 피함
    private void OnPlacedShipRowClickedFromUI(int index, string hullSubType)
    {
        OnPlacedShipRowClicked(index, hullSubType);
        Sync3DShipOutlineSelection(index);
    }

    // SpaceShip.SetShipSelected는 전역 이벤트(OnGlobalShipSelected) 구독으로 자기 자신인지 비교해 아웃라인을 켜고 끄므로,
    // 어느 진입점(UI 행 클릭이든 3D 클릭이든)에서 왔든 이 이벤트만 발행하면 내/적 함대 구분 없이 정확한 함선에 아웃라인이 붙음
    private void Sync3DShipOutlineSelection(int index)
    {
        // 편집 모드는 항상 살아있는 내 함대를 다시 조회(전투/씬 전환으로 인스턴스가 바뀌어도 최신 반영), 읽기전용은 열릴 때 주입된 대상 함대 사용
        SpaceFleet syncFleet = m_isReadOnlyMode == true ? m_targetFleet : ObjectManager.Instance.GetMyFleet();
        if (syncFleet == null) return;

        SpaceShip ship = syncFleet.m_ships.Find(s => s != null && s.m_shipInfo.positionIndex == index);
        if (ship != null)
            EventManager.Trigger_SpaceShipSelected(ship);
    }

    // 3D 함선 클릭 등 외부 진입점에서 특정 함선을 선택 상태로 표시 — positionIndex는 SpaceShip.m_shipInfo.positionIndex와 동일 기준(슬롯 순서).
    // 이 메서드는 OnShipSelectedWhileOpen/UIPanelSpace.OnShipSelectedAutoTabSwitch 같은 SpaceShipSelected 이벤트 구독 콜백
    // 안에서도 호출되므로, 여기서 다시 그 이벤트를 발행하면 무한루프가 됨 — 3D 아웃라인 동기화는 여기서 하지 않음
    public void SelectPlacedShipByPositionIndex(int positionIndex)
    {
        List<PlacedShipView> placedShips = GetCurrentPlacedShips();
        if (positionIndex < 0 || positionIndex >= placedShips.Count) return;

        OnPlacedShipRowClicked(positionIndex, placedShips[positionIndex].hullSubType);
    }

    // ── 함선 타입선택 버튼 — 함체 선택 팝업 오픈/적용 ─────────────────
    private void OnShipTypeSelectClicked(int index)
    {
        if (m_isReadOnlyMode == true || m_hullPicker == null) return;

        List<PlacedShipView> placedShips = GetCurrentPlacedShips();
        string currentHullSubType = index < placedShips.Count ? placedShips[index].hullSubType : null;
        ModuleData currentHull = string.IsNullOrEmpty(currentHullSubType) == false ? DataManager.Instance.m_dataTableModule.GetModuleDataFromTable(currentHullSubType) : null;
        ModuleHullInfo currentModules = index < placedShips.Count ? placedShips[index].modules : null;

        FleetComposition composition = DataManager.Instance.m_currentFleetComposition;
        if (composition == null) return;

        // 이 슬롯이 현재 점유 중인 지휘력은 미리 빼둠 — 팝업에서 후보를 고를 때마다 그 비용만 더해 미리보기 산출
        // 정적 statPoint가 아니라 슬롯의 실제 코스트(토글로 추가/해제된 모듈 반영)를 빼야 함
        int currentSlotCommandCost = composition.GetSlotCommandCost(index);
        int usedCommandPowerExcludingThisSlot = composition.GetUsedCommandPower() - currentSlotCommandCost;
        int maxCommandPower = composition.GetMaxCommandPower();
        HashSet<string> archetypesUsedByOtherSlots = ComputeArchetypesUsedByOtherSlots(placedShips, index);

        m_hullPicker.Open(ComputeUnlockedHulls(), currentHull, currentModules, currentSlotCommandCost, usedCommandPowerExcludingThisSlot, maxCommandPower, archetypesUsedByOtherSlots,
            (selectedHullSubType, onProcessed) => ApplyHullToSlot(index, selectedHullSubType, onProcessed),
            onProcessed => RemoveShipFromSlot(index, onProcessed));
    }

    // 확인 버튼으로 선택된 함체를 해당 슬롯에 배치 — 기존 드래그앤드롭 배치 핵심 로직과 동일, dropIndex 대신 slotIndex 사용.
    // 서버 응답이 성공한 뒤에야 로컬 편성/3D 함선을 바꾼다. onProcessed(true)=함체 선택 팝업 닫기, (false)=팝업 유지(선택을 그대로 두고 다시 시도)
    private void ApplyHullToSlot(int slotIndex, string hullSubType, System.Action<bool> onProcessed)
    {
        if (string.IsNullOrEmpty(hullSubType) == true)
        {
            onProcessed(true);
            return;
        }

        FleetComposition composition = DataManager.Instance.m_currentFleetComposition;
        if (composition == null)
        {
            onProcessed(true);
            return;
        }

        // 전/후방은 함선이 아니라 슬롯(인덱스)에 종속된 값 — 기존에 함선이 있던 슬롯을 교체할 때는 그 슬롯의 기존 전/후방을 유지,
        // 비어있던 슬롯에 처음 배치할 때만 기본값(전방)을 사용
        List<FleetSlotEntry> placedShipsBeforePlace = composition.GetPlacedShips();
        bool slotIsFront = slotIndex < placedShipsBeforePlace.Count ? placedShipsBeforePlace[slotIndex].isFront : true;

        // 함체를 바꾸면 이전에 장착돼 있던 모듈은 이어받지 않고 항상 새 함체의 기본 로드아웃으로 리셋됨 — 각 함체(아키타입)는
        // 정해진 모듈 세팅(슬롯 구성)을 가지므로 다른 함체의 모듈 개수/구성을 유지할 이유가 없음(null을 넘기면 CheckPlaceShipAt/TryPlaceShipAt이
        // 내부에서 BuildDefaultLevel1Modules로 해석함)
        EFleetPlaceResult result = composition.CheckPlaceShipAt(slotIndex, hullSubType, slotIsFront, null);
        if (result != EFleetPlaceResult.Success)
        {
            string messageKey = result == EFleetPlaceResult.NotEnoughCommandPower
                ? "UIFleet_PlaceFailed_NotEnoughCommandPower"
                : "UIFleet_PlaceFailed_HullNotFound";
            ShowPlaceFailedPopup(messageKey);
            onProcessed(false);
            return;
        }

        NetworkManager.Instance.PlaceFleetShip(new FleetPlaceShipRequest
        {
            slotIndex = slotIndex,
            hullSubType = hullSubType,
            isFront = slotIsFront,
        }, response =>
        {
            if (response.errorCode != 0)
            {
                OnPlaceFleetShipFailed(response.errorCode);
                onProcessed(false);
                return;
            }

            CommitHullPlacement(slotIndex, hullSubType, slotIsFront);
            onProcessed(true);
        });
    }

    // Remove 버튼으로 이 슬롯의 함선을 배치 해제 — ApplyHullToSlot과 동일한 서버 확정 후 로컬 반영 패턴
    private void RemoveShipFromSlot(int slotIndex, System.Action<bool> onProcessed)
    {
        FleetComposition composition = DataManager.Instance.m_currentFleetComposition;
        if (composition == null)
        {
            onProcessed(true);
            return;
        }

        NetworkManager.Instance.RemoveFleetShip(new FleetRemoveShipRequest { slotIndex = slotIndex }, response =>
        {
            if (response.errorCode != 0)
            {
                NetworkManager.Instance.ShowRequestFailedPopup(response.errorCode);
                onProcessed(false);
                return;
            }

            CommitShipRemoval(slotIndex);
            onProcessed(true);
        });
    }

    // 서버가 배치 해제를 확정한 뒤(서버 미등록 튜토리얼 함대는 즉시) 로컬 편성과 3D 함선을 실제로 비움
    private void CommitShipRemoval(int slotIndex)
    {
        FleetComposition composition = DataManager.Instance.m_currentFleetComposition;
        if (composition == null) return;

        composition.RemoveShip(slotIndex);
        ObjectManager.Instance.RemoveMyFleetShipAt(slotIndex);
        RefreshFleetComposition();
    }

    // 서버가 배치를 확정한 뒤(서버 미등록 튜토리얼 함대는 즉시) 로컬 편성과 3D 함선을 실제로 바꿈
    private void CommitHullPlacement(int slotIndex, string hullSubType, bool slotIsFront)
    {
        FleetComposition composition = DataManager.Instance.m_currentFleetComposition;
        if (composition == null) return;

        // 함체 교체는 항상 새 함체의 기본 로드아웃으로 리셋됨(ApplyHullToSlot 참고) — modules=null을 넘기면
        // TryPlaceShipAt 내부에서 기본 로드아웃(레벨1 전 슬롯 장착)으로 해석되어 저장됨
        EFleetPlaceResult result = composition.TryPlaceShipAt(slotIndex, hullSubType, slotIsFront, null);
        if (result != EFleetPlaceResult.Success)
        {
            Debug.LogError($"[UIPanelFleet] 배치 확정 후 로컬 편성 반영 실패: {result} slot={slotIndex} hull={hullSubType}");
            return;
        }

        // 저장된 기본 로드아웃을 composition에서 다시 꺼내 3D 스폰에 넘김
        ModuleHullInfo resolvedModules = composition.GetSlotModules(slotIndex);
        ObjectManager.Instance.ReplaceMyFleetShipAt(slotIndex, hullSubType, slotIsFront, resolvedModules);
        RefreshFleetComposition();

        // 함체 교체로 함선이 완전히 재스폰되면 새 인스턴스의 3D 아웃라인은 기본 꺼짐 상태 — 이 슬롯이 선택 중이었다면 재동기화.
        // Sync3DShipOutlineSelection(이벤트 브로드캐스트)는 쓰지 않음 — SpaceShip의 SpaceShipSelected 구독이 Start()에서 등록되는데,
        // 방금 스폰된 새 인스턴스는 같은 프레임엔 아직 Start()가 안 돌아 이벤트를 못 받음. 직접 호출로 그 타이밍 문제를 우회
        if (slotIndex == m_selectedSlotIndex)
        {
            SpaceFleet myFleet = ObjectManager.Instance.GetMyFleet();
            SpaceShip newShip = myFleet != null ? myFleet.m_ships.Find(s => s != null && s.m_shipInfo.positionIndex == slotIndex) : null;
            if (newShip != null)
                newShip.SetShipSelected(true);
        }
    }

    // 서버가 배치를 거부했거나 응답이 없을 때 — 로컬 편성/3D 함선은 아직 바꾸지 않았으므로 되돌릴 것 없이 안내만 띄움
    // 클라 사전검증(CheckPlaceShipAt)과 서버 검증(FleetService.placeFleetShip) 조건은 동일해 정상 플레이에선 거부되지 않음
    private void OnPlaceFleetShipFailed(int errorCodeValue)
    {
        ServerErrorCode errorCode = (ServerErrorCode)errorCodeValue;
        string messageKey = null;
        if (errorCode == ServerErrorCode.PLACE_FLEET_SHIP_FAIL_INSUFFICIENT_COMMANDER_LEVEL || errorCode == ServerErrorCode.PLACE_FLEET_SHIP_FAIL_SLOT_LOCKED)
            messageKey = "UIFleet_PlaceFailed_Locked";
        else if (errorCode == ServerErrorCode.PLACE_FLEET_SHIP_FAIL_NOT_ENOUGH_COMMAND_POWER)
            messageKey = "UIFleet_PlaceFailed_NotEnoughCommandPower";
        else if (errorCode == ServerErrorCode.PLACE_FLEET_SHIP_FAIL_HULL_NOT_FOUND)
            messageKey = "UIFleet_PlaceFailed_HullNotFound";
        else if (errorCode == ServerErrorCode.PLACE_FLEET_SHIP_FAIL_DUPLICATE_ARCHETYPE)
            messageKey = "UIFleet_PlaceFailed_DuplicateArchetype";

        Debug.LogError($"[UIPanelFleet] PlaceFleetShip 실패: {errorCodeValue}");
        if (messageKey == null)
        {
            NetworkManager.Instance.ShowRequestFailedPopup(errorCodeValue); // 무응답은 네트워크 계층이 이미 안내함
            return;
        }

        ShowPlaceFailedPopup(messageKey);
    }

    private void ShowPlaceFailedPopup(string messageOrKey, bool isLocalizationKey = true)
    {
        UIManager.Instance.ShowConfirmPopup(new ConfirmPopupConfig
        {
            message = isLocalizationKey == true ? LocalizationManager.Instance.Get(messageOrKey) : messageOrKey,
            onConfirm = () => { },
            autoCloseSec = 2.5f,
        });
    }
}
