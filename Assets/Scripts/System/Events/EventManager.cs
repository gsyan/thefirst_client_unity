// 게임 전역 이벤트 허브 — 씬/컴포넌트 간 의존성 없이 발행/구독
// 로그아웃 시 UnsubscribeAll()로 리플렉션 기반 일괄 해제
using System;
using System.Reflection;
using UnityEngine;

public static class EventManager
{
    // 로그아웃 등 씬 전환 시 모든 이벤트 구독 해제 (리플렉션으로 자동 처리)
    public static void UnsubscribeAll()
    {
        var fields = typeof(EventManager).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        for (int i = 0; i < fields.Length; i++)
        {
            if (typeof(Delegate).IsAssignableFrom(fields[i].FieldType) == true)
                fields[i].SetValue(null, null);
        }
    }

    #region ModuleHull -----------------------------------------------------------------------
    public static event Action<ModuleHull> OnModuleHullDestroyed;
    public static void Trigger_ModuleHullDestroyed(ModuleHull body) { OnModuleHullDestroyed?.Invoke(body); }
    public static void Subscribe_ModuleHullDestroyed(Action<ModuleHull> cb)   { OnModuleHullDestroyed += cb; }
    public static void Unsubscribe_ModuleHullDestroyed(Action<ModuleHull> cb) { OnModuleHullDestroyed -= cb; }
    #endregion

    # region Commander Level, Mineral ----------------------------------------------------------------------
    // CommanderLevel
    public static event Action<int> OnCommanderLevelChanged;
    public static void TriggerCommanderLevelChange(int commanderLevel)
    {
        OnCommanderLevelChanged?.Invoke(commanderLevel);
    }
    public static void Subscribe_CommanderLevelChanged(Action<int> callback)
    {
        OnCommanderLevelChanged += callback;
    }
    public static void Unsubscribe_CommanderLevelChanged(Action<int> callback)
    {
        OnCommanderLevelChanged -= callback;
    }

    // exp — 값을 직접 대입하지 말고 반드시 Commander.UpdateExp()를 거칠 것(이 이벤트가 자동 발행됨)
    public static event Action<int> OnCommanderExpChanged;
    public static void TriggerCommanderExpChanged(int exp) { OnCommanderExpChanged?.Invoke(exp); }
    public static void Subscribe_CommanderExpChanged(Action<int> callback)   { OnCommanderExpChanged += callback; }
    public static void Unsubscribe_CommanderExpChanged(Action<int> callback) { OnCommanderExpChanged -= callback; }

    // pvpPoint
    public static event Action<int> OnPvpPointChanged;
    public static void TriggerPvpPointChanged(int pvpPoint) { OnPvpPointChanged?.Invoke(pvpPoint); }
    public static void Subscribe_PvpPointChanged(Action<int> callback)   { OnPvpPointChanged += callback; }
    public static void Unsubscribe_PvpPointChanged(Action<int> callback) { OnPvpPointChanged -= callback; }


    // achievementPoint — 값을 직접 대입하지 말고 반드시 Commander.UpdateAchievementPoint()를 거칠 것(이 이벤트가 자동 발행됨)
    public static event Action<int> OnAchievementPointChanged;
    public static void TriggerAchievementPointChanged(int achievementPoint) { OnAchievementPointChanged?.Invoke(achievementPoint); }
    public static void Subscribe_AchievementPointChanged(Action<int> callback)   { OnAchievementPointChanged += callback; }
    public static void Unsubscribe_AchievementPointChanged(Action<int> callback) { OnAchievementPointChanged -= callback; }

    // hasUnclaimedAchievement — 값을 직접 대입하지 말고 반드시 Commander.UpdateHasUnclaimedAchievement()를 거칠 것(이 이벤트가 자동 발행됨)
    public static event Action<bool> OnUnclaimedAchievementChanged;
    public static void TriggerUnclaimedAchievementChanged(bool hasUnclaimedAchievement) { OnUnclaimedAchievementChanged?.Invoke(hasUnclaimedAchievement); }
    public static void Subscribe_UnclaimedAchievementChanged(Action<bool> callback)   { OnUnclaimedAchievementChanged += callback; }
    public static void Unsubscribe_UnclaimedAchievementChanged(Action<bool> callback) { OnUnclaimedAchievementChanged -= callback; }

    // hasUnclaimedDailyBonus — 값을 직접 대입하지 말고 반드시 Commander.UpdateHasUnclaimedDailyBonus()를 거칠 것(이 이벤트가 자동 발행됨)
    public static event Action<bool> OnUnclaimedDailyBonusChanged;
    public static void TriggerUnclaimedDailyBonusChanged(bool hasUnclaimedDailyBonus) { OnUnclaimedDailyBonusChanged?.Invoke(hasUnclaimedDailyBonus); }
    public static void Subscribe_UnclaimedDailyBonusChanged(Action<bool> callback)   { OnUnclaimedDailyBonusChanged += callback; }
    public static void Unsubscribe_UnclaimedDailyBonusChanged(Action<bool> callback) { OnUnclaimedDailyBonusChanged -= callback; }

    #endregion Commander Tech, Mineral ----------------------------------------------------------------------
    
    # region Fleet ShipCount / HP----------------------------------------------------------------------
    public static event Action OnFleetShipCountChanged;
    public static void Trigger_FleetShipCountChanged()
    {
        OnFleetShipCountChanged?.Invoke();
    }
    public static void Subscribe_FleetShipCountChanged(Action callback)
    {
        OnFleetShipCountChanged += callback;
    }
    public static void Unsubscribe_FleetShipCountChanged(Action callback)
    {
        OnFleetShipCountChanged -= callback;
    }

    public static event Action OnFleetUpdateHP;
    public static void Trigger_FleetUpdateHP()
    {
        OnFleetUpdateHP?.Invoke();
    }
    public static void Subscribe_FleetUpdateHP(Action callback)
    {
        OnFleetUpdateHP += callback;
    }
    public static void Unsubscribe_FleetUpdateHP(Action callback)
    {
        OnFleetUpdateHP -= callback;
    }

    // 함대 스폰/교체 시점 (튜토리얼→실제 함대 전환 포함) — 스폰 시점에 UI가 아직 없어도 이 이벤트로 뒤늦게 바인딩 가능
    public static event Action OnMyFleetSet;
    public static void Trigger_MyFleetSet()
    {
        OnMyFleetSet?.Invoke();
    }
    public static void Subscribe_MyFleetSet(Action callback)
    {
        OnMyFleetSet += callback;
    }
    public static void Unsubscribe_MyFleetSet(Action callback)
    {
        OnMyFleetSet -= callback;
    }

    public static event Action<EFormationType> OnFormationChanged;
    public static void Trigger_FormationChanged(EFormationType formation)
    {
        OnFormationChanged?.Invoke(formation);
    }
    public static void Subscribe_FormationChanged(Action<EFormationType> callback)
    {
        OnFormationChanged += callback;
    }
    public static void Unsubscribe_FormationChanged(Action<EFormationType> callback)
    {
        OnFormationChanged -= callback;
    }

    # endregion Fleet --------------------------------------------------------------------

    # region Ship ----------------------------------------------------------------------
    public static event Action<SpaceShip> OnSpaceShipSelected;
    public static void Trigger_SpaceShipSelected(SpaceShip ship)
    {
        OnSpaceShipSelected?.Invoke(ship);
    }
    public static void Subscribe_SpaceShipSelected(Action<SpaceShip> callback)
    {
        OnSpaceShipSelected += callback;
    }
    public static void Unsubscribe_SpaceShipSelected(Action<SpaceShip> callback)
    {
        OnSpaceShipSelected -= callback;
    }

    public static event Action OnShipUpdateHP;
    public static void Trigger_ShipUpdateHP()
    {
        OnShipUpdateHP?.Invoke();
    }
    public static void Subscribe_ShipUpdateHP(Action callback)
    {
        OnShipUpdateHP += callback;
    }
    public static void Unsubscribe_ShipUpdateHP(Action callback)
    {
        OnShipUpdateHP -= callback;
    }
    
    public static event Action<SpaceShip> OnShipStatsChanged;
    public static void Trigger_ShipStatsChanged(SpaceShip ship)
    {
        OnShipStatsChanged?.Invoke(ship);
    }
    public static void Subscribe_ShipStatsChanged(Action<SpaceShip> callback)
    {
        OnShipStatsChanged += callback;
    }
    public static void Unsubscribe_ShipStatsChanged(Action<SpaceShip> callback)
    {
        OnShipStatsChanged -= callback;
    }

    // Body 프리팹 교체로 물리적 크기가 변했을 때
    public static event Action<SpaceShip> OnShipBodyChanged;
    public static void Trigger_ShipBodyChanged(SpaceShip ship)
    {
        OnShipBodyChanged?.Invoke(ship);
    }
    public static void Subscribe_ShipBodyChanged(Action<SpaceShip> callback)
    {
        OnShipBodyChanged += callback;
    }
    public static void Unsubscribe_ShipBodyChanged(Action<SpaceShip> callback)
    {
        OnShipBodyChanged -= callback;
    }

    # endregion Ship --------------------------------------------------------------------
    

    # region Module ----------------------------------------------------------------------

    public static event Action<SpaceShip, ModuleBase> OnSpaceShipModuleSelected;
    public static void TriggerSpaceShipModuleSelected(SpaceShip ship, ModuleBase module)
    {
        OnSpaceShipModuleSelected?.Invoke(ship, module);
    }
    public static void Subscribe_SpaceShipModuleSelected(Action<SpaceShip, ModuleBase> callback)
    {
        OnSpaceShipModuleSelected += callback;
    }
    public static void Unsubscribe_SpaceShipModuleSelected(Action<SpaceShip, ModuleBase> callback)
    {
        OnSpaceShipModuleSelected -= callback;
    }

    # endregion Module --------------------------------------------------------------------


    // Camera Focus Change
    public static event Action<ECameraFocusTarget> OnCameraFocusTargetChanged;
    public static void TriggerCameraFocusTargetChanged(ECameraFocusTarget target)
    {
        OnCameraFocusTargetChanged?.Invoke(target);
    }
    public static void Subscribe_CameraFocusTargetChanged(Action<ECameraFocusTarget> callback)
    {
        OnCameraFocusTargetChanged += callback;
    }
    public static void Unsubscribe_CameraFocusTargetChanged(Action<ECameraFocusTarget> callback)
    {
        OnCameraFocusTargetChanged -= callback;
    }

    // 갤럭시뷰 → 함대뷰 카메라 복귀 완료
    public static event Action OnFleetViewRestored;
    public static void TriggerFleetViewRestored() { OnFleetViewRestored?.Invoke(); }
    public static void Subscribe_FleetViewRestored(Action callback)   { OnFleetViewRestored += callback; }
    public static void Unsubscribe_FleetViewRestored(Action callback) { OnFleetViewRestored -= callback; }

    // Camera Viewport Open Ratio (0 = 전체화면, 1 = UI 열림)
    public static event Action<float> OnCameraViewportChanged;
    public static void TriggerCameraViewportChanged(float ratio)
    {
        OnCameraViewportChanged?.Invoke(ratio);
    }
    public static void Subscribe_CameraViewportChanged(Action<float> callback)
    {
        OnCameraViewportChanged += callback;
    }
    public static void Unsubscribe_CameraViewportChanged(Action<float> callback)
    {
        OnCameraViewportChanged -= callback;
    }

    // 플레이어 함대 전멸
    public static event Action OnMyFleetDestroyed;
    public static void Trigger_MyFleetDestroyed()
    {
        OnMyFleetDestroyed?.Invoke();
    }
    public static void Subscribe_MyFleetDestroyed(Action callback)
    {
        OnMyFleetDestroyed += callback;
    }
    public static void Unsubscribe_MyFleetDestroyed(Action callback)
    {
        OnMyFleetDestroyed -= callback;
    }

    // 플레이어 함대 상태 변경 (SpaceFleet.SetFleetState에서 발행)
    public static event Action<EUnitState> OnMyFleetStateChanged;
    public static void TriggerMyFleetStateChanged(EUnitState state) { OnMyFleetStateChanged?.Invoke(state); }
    public static void Subscribe_MyFleetStateChanged(Action<EUnitState> callback)   { OnMyFleetStateChanged += callback; }
    public static void Unsubscribe_MyFleetStateChanged(Action<EUnitState> callback) { OnMyFleetStateChanged -= callback; }

    // 탐사 탭 열림/닫힘
    public static event Action OnExplorationTabOpened;
    public static void TriggerExplorationTabOpened() { OnExplorationTabOpened?.Invoke(); }
    public static void Subscribe_ExplorationTabOpened(Action callback)   { OnExplorationTabOpened += callback; }
    public static void Unsubscribe_ExplorationTabOpened(Action callback) { OnExplorationTabOpened -= callback; }

    public static event Action OnExplorationTabClosed;
    public static void TriggerExplorationTabClosed() { OnExplorationTabClosed?.Invoke(); }
    public static void Subscribe_ExplorationTabClosed(Action callback)   { OnExplorationTabClosed += callback; }
    public static void Unsubscribe_ExplorationTabClosed(Action callback) { OnExplorationTabClosed -= callback; }

    // 존런 종료(탈출 성공 또는 포기 확정) — 셀 단위 전투 종료와 달리 런 전체가 끝나는 시점에만 발행
    public static event Action OnZoneRunEnded;
    public static void Trigger_ZoneRunEnded() { OnZoneRunEnded?.Invoke(); }
    public static void Subscribe_ZoneRunEnded(Action callback)   { OnZoneRunEnded += callback; }
    public static void Unsubscribe_ZoneRunEnded(Action callback) { OnZoneRunEnded -= callback; }

    // UIManager 패널 스택의 top이 바뀔 때 발행 — 진입 버튼 하이라이트 갱신 및 메인 UI 진입 버튼 노출 판단(스택 깊이==1)에 사용
    public static event Action<string> OnCurrentPanelChanged;
    public static void TriggerCurrentPanelChanged(string panelName) { OnCurrentPanelChanged?.Invoke(panelName); }
    public static void Subscribe_CurrentPanelChanged(Action<string> callback)   { OnCurrentPanelChanged += callback; }
    public static void Unsubscribe_CurrentPanelChanged(Action<string> callback) { OnCurrentPanelChanged -= callback; }

    // 갤럭시 뷰 애니메이션 완료
    public static event Action OnGalaxyViewSettled;
    public static void TriggerGalaxyViewSettled() { OnGalaxyViewSettled?.Invoke(); }
    public static void Subscribe_GalaxyViewSettled(Action callback)   { OnGalaxyViewSettled += callback; }
    public static void Unsubscribe_GalaxyViewSettled(Action callback) { OnGalaxyViewSettled -= callback; }

    public static event Action OnRetreatExploration;
    public static void TriggerRetreatExploration() { OnRetreatExploration?.Invoke(); }
    public static void Subscribe_RetreatExploration(Action callback)   { OnRetreatExploration += callback; }
    public static void Unsubscribe_RetreatExploration(Action callback) { OnRetreatExploration -= callback; }

    public static event Action OnRetreatPvp;
    public static void TriggerRetreatPvp() { OnRetreatPvp?.Invoke(); }
    public static void Subscribe_RetreatPvp(Action callback)   { OnRetreatPvp += callback; }
    public static void Unsubscribe_RetreatPvp(Action callback) { OnRetreatPvp -= callback; }

    // 탐사 셀 전투 통계(BattleStatTracker) 집계 시작(true)/종료(false) — 전투 중 퀘스트 진행도 알림(UIBattleProgressNotice)용
    public static event Action<bool> OnBattleStatCollectingChanged;
    public static void Trigger_BattleStatCollectingChanged(bool isCollecting)
    {
        if (OnBattleStatCollectingChanged != null) OnBattleStatCollectingChanged(isCollecting);
    }
    public static void Subscribe_BattleStatCollectingChanged(Action<bool> callback)   { OnBattleStatCollectingChanged += callback; }
    public static void Unsubscribe_BattleStatCollectingChanged(Action<bool> callback) { OnBattleStatCollectingChanged -= callback; }

    // 셀 클리어/존 탈출을 서버가 확정한 응답을 받은 시점 — 서버에서만 오르는 일일퀘스트 진행도(셀 클리어 등)를 다시 받아 알림 표시용
    public static event Action OnDailyProgressConfirmed;
    public static void Trigger_DailyProgressConfirmed()
    {
        if (OnDailyProgressConfirmed != null) OnDailyProgressConfirmed();
    }
    public static void Subscribe_DailyProgressConfirmed(Action callback)   { OnDailyProgressConfirmed += callback; }
    public static void Unsubscribe_DailyProgressConfirmed(Action callback) { OnDailyProgressConfirmed -= callback; }

    public static event Action<bool> OnZoneStageBattleEnd;
    public static void TriggerZoneStageBattleEnd(bool isVictory) { OnZoneStageBattleEnd?.Invoke(isVictory); }
    public static void Subscribe_ZoneStageBattleEnd(Action<bool> callback)   { OnZoneStageBattleEnd += callback; }
    public static void Unsubscribe_ZoneStageBattleEnd(Action<bool> callback) { OnZoneStageBattleEnd -= callback; }

    // 전투 승패와 무관하게, 셀 전투 결과가 완전히 반영되고 그리드 패널이 실제로 다시 보이는 시점(보상카드 팝업 등 후속 처리가 전부 끝난 뒤)
    public static event Action OnZoneCellReturnedToGrid;
    public static void TriggerZoneCellReturnedToGrid() { OnZoneCellReturnedToGrid?.Invoke(); }
    public static void Subscribe_ZoneCellReturnedToGrid(Action callback)   { OnZoneCellReturnedToGrid += callback; }
    public static void Unsubscribe_ZoneCellReturnedToGrid(Action callback) { OnZoneCellReturnedToGrid -= callback; }

    public static event Action OnPvpBattleStart;
    public static void TriggerPvpBattleStart() { OnPvpBattleStart?.Invoke(); }
    public static void Subscribe_PvpBattleStart(Action callback)   { OnPvpBattleStart += callback; }
    public static void Unsubscribe_PvpBattleStart(Action callback) { OnPvpBattleStart -= callback; }

    public static event Action<bool> OnPvpBattleEnd;
    public static void TriggerPvpBattleEnd(bool isVictory) { OnPvpBattleEnd?.Invoke(isVictory); }
    public static void Subscribe_PvpBattleEnd(Action<bool> callback)   { OnPvpBattleEnd += callback; }
    public static void Unsubscribe_PvpBattleEnd(Action<bool> callback) { OnPvpBattleEnd -= callback; }

    // 존 진입 (zoneNumber, cellDisplay)
    public static event Action<int, string> OnZoneEntered;
    public static void TriggerZoneEntered(int zoneNumber, string cellDisplay)
    {
        OnZoneEntered?.Invoke(zoneNumber, cellDisplay);
    }
    public static void Subscribe_ZoneEntered(Action<int, string> callback)
    {
        OnZoneEntered += callback;
    }
    public static void Unsubscribe_ZoneEntered(Action<int, string> callback)
    {
        OnZoneEntered -= callback;
    }

    // Zone 모든 적 함대 격멸 (kill 보상용)
    public static event Action OnAllEnemyFleetKilled;
    public static void Trigger_AllEnemyFleetKilled()
    {
        OnAllEnemyFleetKilled?.Invoke();
    }
    public static void Subscribe_AllEnemyFleetKilled(Action callback)
    {
        OnAllEnemyFleetKilled += callback;
    }
    public static void Unsubscribe_AllEnemyFleetKilled(Action callback)
    {
        OnAllEnemyFleetKilled -= callback;
    }

    // PvP 전투 결과 (isVictory, scoreChange, newScore, newRank)
    public static event Action<bool, int, int, int> OnPvpBattleResult;
    public static void TriggerPvpBattleResult(bool isVictory, int scoreChange, int newScore, int newRank)
    {
        OnPvpBattleResult?.Invoke(isVictory, scoreChange, newScore, newRank);
    }
    public static void Subscribe_PvpBattleResult(Action<bool, int, int, int> callback)
    {
        OnPvpBattleResult += callback;
    }
    public static void Unsubscribe_PvpBattleResult(Action<bool, int, int, int> callback)
    {
        OnPvpBattleResult -= callback;
    }

    // 게임 속도 변경 (speed = timeScale 값, pitch = 오디오 피치)
    public static event Action<float, float> OnGameSpeedChanged;
    public static void Trigger_GameSpeedChanged(float speed, float pitch)
    {
        OnGameSpeedChanged?.Invoke(speed, pitch);
    }
    public static void Subscribe_GameSpeedChanged(Action<float, float> callback)
    {
        OnGameSpeedChanged += callback;
    }
    public static void Unsubscribe_GameSpeedChanged(Action<float, float> callback)
    {
        OnGameSpeedChanged -= callback;
    }

    // 전술 옵션 변경 (tacticOptions 비트마스크: 0=빔, 1=미사일, 2=함재기, 3=수리, 4=실드, 5=요격체)
    public static event Action<int> OnTacticOptionsChanged;
    public static void Trigger_TacticOptionsChanged(int tacticOptions) { OnTacticOptionsChanged?.Invoke(tacticOptions); }
    public static void Subscribe_TacticOptionsChanged(Action<int> callback)   { OnTacticOptionsChanged += callback; }
    public static void Unsubscribe_TacticOptionsChanged(Action<int> callback) { OnTacticOptionsChanged -= callback; }

    // 전술 자원 지불 — 내 함대가 전술 행동(발사/발진/수리/충전/요격체 생성) 비용을 실제로 낸 순간 발행. tacticIndex는 tacticOptions 비트 순서와 같음(0=빔 ... 5=요격체), amount는 패시브 절감 반영 후 지불량
    public static event Action<int, int> OnTacticCostSpent;
    public static void Trigger_TacticCostSpent(int tacticIndex, int amount)
    {
        if (OnTacticCostSpent != null)
            OnTacticCostSpent.Invoke(tacticIndex, amount);
    }
    public static void Subscribe_TacticCostSpent(Action<int, int> callback)   { OnTacticCostSpent += callback; }
    public static void Unsubscribe_TacticCostSpent(Action<int, int> callback) { OnTacticCostSpent -= callback; }

    // 자원(Resource) 현재치 변경 — UIPanelBattle이 매 프레임 소모 계산 후 발행, UIBattleView/UIPanelFleet가 게이지 표시만 갱신
    public static event Action<float, int> OnResourceChanged;
    public static void Trigger_ResourceChanged(float current, int max) { OnResourceChanged?.Invoke(current, max); }
    public static void Subscribe_ResourceChanged(Action<float, int> callback)   { OnResourceChanged += callback; }
    public static void Unsubscribe_ResourceChanged(Action<float, int> callback) { OnResourceChanged -= callback; }

    // 광물(Mineral) 현재치 변경 — 존런 전용 재화, 자원충전 소모/약탈·탐사 획득 등 변경 지점에서 발행
    public static event Action<int> OnMineralAmountChanged;
    public static void Trigger_MineralAmountChanged(int amount) { OnMineralAmountChanged?.Invoke(amount); }
    public static void Subscribe_MineralAmountChanged(Action<int> callback)   { OnMineralAmountChanged += callback; }
    public static void Unsubscribe_MineralAmountChanged(Action<int> callback) { OnMineralAmountChanged -= callback; }

    // 보상카드 지속버프(RewardCardSessionState) 구성이 바뀜 — 구매/재접속복구/런종료 등 ObjectManager.RefreshRewardCardBuffsOnMyFleet와 같이 호출
    // UIPanelExplorationGrid/UIPanelBattle의 버프 아이콘 배지(UIRewardCardBuffDisplay)가 열려있지 않아도 갱신되도록 발행
    public static event Action OnRewardCardBuffsChanged;
    public static void Trigger_RewardCardBuffsChanged() { OnRewardCardBuffsChanged?.Invoke(); }
    public static void Subscribe_RewardCardBuffsChanged(Action callback)   { OnRewardCardBuffsChanged += callback; }
    public static void Unsubscribe_RewardCardBuffsChanged(Action callback) { OnRewardCardBuffsChanged -= callback; }

    // Module Replaced (oldModule, newModule)
    public static event Action<ModuleBase, ModuleBase> OnModuleReplaced;
    public static void TriggerModuleReplaced(ModuleBase oldModule, ModuleBase newModule)
    {
        OnModuleReplaced?.Invoke(oldModule, newModule);
    }
    public static void Subscribe_ModuleReplaced(Action<ModuleBase, ModuleBase> callback)
    {
        OnModuleReplaced += callback;
    }
    public static void Unsubscribe_ModuleReplaced(Action<ModuleBase, ModuleBase> callback)
    {
        OnModuleReplaced -= callback;
    }

    // Empty Space Tapped — 3D 빈공간 탭 (UI/함선/모듈 아닌 곳)
    public static event Action OnEmptySpaceTapped;
    public static void Trigger_EmptySpaceTapped() { OnEmptySpaceTapped?.Invoke(); }
    public static void Subscribe_EmptySpaceTapped(Action callback) { OnEmptySpaceTapped += callback; }
    public static void Unsubscribe_EmptySpaceTapped(Action callback) { OnEmptySpaceTapped -= callback; }

    // 탐사 그리드 셀 3D 클릭 (갤럭시뷰 전용) — CameraController.HandleGalaxyGridSelection에서 발행
    public static event Action<GridCell3D> OnExplorationGridCellClicked;
    public static void Trigger_ExplorationGridCellClicked(GridCell3D cell) { OnExplorationGridCellClicked?.Invoke(cell); }
    public static void Subscribe_ExplorationGridCellClicked(Action<GridCell3D> callback) { OnExplorationGridCellClicked += callback; }
    public static void Unsubscribe_ExplorationGridCellClicked(Action<GridCell3D> callback) { OnExplorationGridCellClicked -= callback; }

    // 튜토리얼 AnyClick(화면 아무 곳이나 클릭) 대기 상태 변경 — HandleInputMouse/HandleInputTouch가 로컬 캐시 갱신용으로 구독
    public static event Action<bool> OnTutorialWaitingForAnyClickChanged;
    public static void Trigger_TutorialWaitingForAnyClickChanged(bool isWaiting) { OnTutorialWaitingForAnyClickChanged?.Invoke(isWaiting); }
    public static void Subscribe_TutorialWaitingForAnyClickChanged(Action<bool> callback) { OnTutorialWaitingForAnyClickChanged += callback; }
    public static void Unsubscribe_TutorialWaitingForAnyClickChanged(Action<bool> callback) { OnTutorialWaitingForAnyClickChanged -= callback; }

    // 화면 클릭으로 튜토리얼 AnyClick 소비 요청 — HandleInputMouse/HandleInputTouch가 release 시점에 발행, TutorialManager가 구독해서 실제 진행 처리
    public static event Action OnConsumeAnyClick;
    public static void Trigger_ConsumeAnyClick() { OnConsumeAnyClick?.Invoke(); }
    public static void Subscribe_ConsumeAnyClick(Action callback) { OnConsumeAnyClick += callback; }
    public static void Unsubscribe_ConsumeAnyClick(Action callback) { OnConsumeAnyClick -= callback; }

    // 튜토리얼 dim 없는(hasHole 없는) 스텝에서 일반 UI(상단 탭 버튼 등) 차단 여부 변경 — 3D 카메라 조작과는 무관
    public static event Action<bool> OnTutorialGeneralUIBlockedChanged;
    public static void Trigger_TutorialGeneralUIBlockedChanged(bool isBlocked) { OnTutorialGeneralUIBlockedChanged?.Invoke(isBlocked); }
    public static void Subscribe_TutorialGeneralUIBlockedChanged(Action<bool> callback) { OnTutorialGeneralUIBlockedChanged += callback; }
    public static void Unsubscribe_TutorialGeneralUIBlockedChanged(Action<bool> callback) { OnTutorialGeneralUIBlockedChanged -= callback; }

    // 리워드 광고 준비 상태 변경 — AdManager가 로드 시작/완료 시점에 발행. 팝업이 열려있는 동안 광고 재로딩 완료를 감지해
    // "광고 보고 리롤" 버튼을 다시 활성화하는 데 사용(리롤 자체는 하루 제한 횟수만 있고 그 외 텀 제한은 없음)
    public static event Action<bool> OnRewardedAdReadyChanged;
    public static void Trigger_RewardedAdReadyChanged(bool isReady) { OnRewardedAdReadyChanged?.Invoke(isReady); }
    public static void Subscribe_RewardedAdReadyChanged(Action<bool> callback) { OnRewardedAdReadyChanged += callback; }
    public static void Unsubscribe_RewardedAdReadyChanged(Action<bool> callback) { OnRewardedAdReadyChanged -= callback; }

    // Tab Selection Changed — 탭 선택 변경 (systemName: TabSystem 고유 이름, tabIndex: -1이면 전체 닫힘)
    public static event Action<string, int> OnTabSelectionChanged;
    public static void Trigger_TabSelectionChanged(string systemName, int tabIndex) { OnTabSelectionChanged?.Invoke(systemName, tabIndex); }
    public static void Subscribe_TabSelectionChanged(Action<string, int> callback) { OnTabSelectionChanged += callback; }
    public static void Unsubscribe_TabSelectionChanged(Action<string, int> callback) { OnTabSelectionChanged -= callback; }

    // VIP 상태 변경 (구매 완료 / FetchVipStatus 완료 시 발행)
    public static event Action OnVipStatusChanged;
    public static void TriggerVipStatusChanged() { OnVipStatusChanged?.Invoke(); }
    public static void Subscribe_VipStatusChanged(Action callback)   { OnVipStatusChanged += callback; }
    public static void Unsubscribe_VipStatusChanged(Action callback) { OnVipStatusChanged -= callback; }

    // 아키타입 모듈 강화 레벨 변경(Commander.UpdateArchetypeUpgradeLevel) — 함대 관리 성능 칸 등 강화 수치를 보여주는 UI 갱신용
    public static event Action OnArchetypeUpgradeChanged;
    public static void TriggerArchetypeUpgradeChanged() { if (OnArchetypeUpgradeChanged != null) OnArchetypeUpgradeChanged.Invoke(); }
    public static void Subscribe_ArchetypeUpgradeChanged(Action callback)   { OnArchetypeUpgradeChanged += callback; }
    public static void Unsubscribe_ArchetypeUpgradeChanged(Action callback) { OnArchetypeUpgradeChanged -= callback; }

    // 일반 IAP 상품 지급 반영 완료(업적포인트 묶음/영구 상품) — 상점 UI의 보유/가격 표시 갱신용
    public static event Action OnIapPurchaseApplied;
    public static void TriggerIapPurchaseApplied() { OnIapPurchaseApplied?.Invoke(); }
    public static void Subscribe_IapPurchaseApplied(Action callback)   { OnIapPurchaseApplied += callback; }
    public static void Unsubscribe_IapPurchaseApplied(Action callback) { OnIapPurchaseApplied -= callback; }

    // 안 읽은 공지 유무 변경 (NoticeManager가 목록 조회/읽음 처리 후 발행) — 공지 버튼 레드닷
    public static event Action<bool> OnNoticeUnreadChanged;
    public static void Trigger_NoticeUnreadChanged(bool hasUnread) { OnNoticeUnreadChanged?.Invoke(hasUnread); }
    public static void Subscribe_NoticeUnreadChanged(Action<bool> callback)   { OnNoticeUnreadChanged += callback; }
    public static void Unsubscribe_NoticeUnreadChanged(Action<bool> callback) { OnNoticeUnreadChanged -= callback; }
}