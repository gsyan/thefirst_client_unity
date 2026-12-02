//------------------------------------------------------------------------------
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.VisualScripting;
using UnityEngine;

public class ModuleHull : ModuleBase
{
    [HideInInspector] public ModuleHullInfo m_moduleHullInfo;

    [HideInInspector] public List<ModuleSlot> m_moduleSlots = new List<ModuleSlot>();
    [HideInInspector] public List<ModuleBeam> m_beams = new List<ModuleBeam>();
    [HideInInspector] public List<ModuleMissile> m_missiles = new List<ModuleMissile>();
    [HideInInspector] public List<ModuleHangar> m_hangars = new List<ModuleHangar>();
    [HideInInspector] public ModuleShield m_shield; // 슬롯/3D 배치 없음 — InitializeModuleHull에서 자식으로 동적 생성
    [HideInInspector] public ModuleInterceptor m_interceptor; // 슬롯/3D 배치 없음(실제 요격체 유닛은 별도 스폰) — InitializeModuleHull에서 자식으로 동적 생성

    // 로드아웃 편집(UIShipLoadoutEditorView) 대상 슬롯의 편집 시작 시점 원본 모듈 스냅샷 — CANCEL 복원에 사용
    // 키 없음 = 편집 대상 아님 / 값 null = 원본이 빈 슬롯 / 값 있음 = 원본 모듈(현재는 비활성화 상태로 보관 중일 수 있음)
    private Dictionary<ModuleSlot, ModuleBase> m_originalModuleBySlot;

    private const float k_hitPenetrationRatio = 0.1f; // 충돌 지점에서 중심부로 파고드는 비율
    [SerializeField] private List<Vector3> m_hitPoints = new List<Vector3>(); // 에디터에서 베이킹, 로컬 좌표

    // 이 함체를 선택하거나 기함으로 볼 때 적용할 카메라 줌 범위 (프리팹에서 설정)
    [SerializeField] public float m_cameraMinZoom = 4f;
    [SerializeField] public float m_cameraMaxZoom = 20f;

    // 요격체 궤도 — 함체마다 크기/형상이 달라 자동 계산 불가, 프리팹에서 직접 조정
    [SerializeField] public float m_interceptorOrbitRadius = 2f;
    [SerializeField] public Transform m_interceptorOrbitCenter; // 궤도 중심점 오브젝트(프리팹에 직접 배치) — 비어있으면 함체 피벗을 그대로 사용

    private float m_repair;
    private float m_speed;

    // 보상카드 지속버프(Buff_ShipHealth) 미반영 원본 최대체력 — RefreshRewardCardBuff()가 이 값 기준으로 m_healthMax를 다시 계산
    private float m_baseHealthMax;
    private float m_baseRepair; // 패시브(체력회복 +N%) 미반영 원본 수리력 — RefreshRewardCardBuff()가 이 값 기준으로 m_repair를 다시 계산(내 함대만)


    public override void ApplyShipStateToModule()
    {
        base.ApplyShipStateToModule();

        // Apply ship state to all modules in slots
        foreach (ModuleSlot slot in m_moduleSlots)
        {
            if (slot != null && slot.transform.childCount > 0)
            {
                ModuleBase module = slot.GetComponentInChildren<ModuleBase>();
                if (module != null && (module is ModulePlaceholder) == false)
                    module.ApplyShipStateToModule();
            }
        }
    }
    
    public override EModuleType GetModuleType()
    {
        return m_moduleHullInfo.moduleType;
    }
    public override string GetModuleSubType()
    {
        return m_moduleHullInfo.moduleSubType;
    }
    public override int GetModuleSlotIndex()
    {
        return m_moduleHullInfo.hullIndex;
    }
    public override int GetModuleLevel()
    {
        return m_moduleHullInfo.moduleLevel;
    }
    public override void SetModuleLevel(int level)
    {
        m_moduleHullInfo.moduleLevel = level;
    }

    public override int GetModuleHullIndex()
    {
        return m_moduleHullInfo.hullIndex;
    }
    public override void SetModuleHullIndex(int hullIndex)
    {
        m_moduleHullInfo.hullIndex = hullIndex;
    }

    // 아키타입 단위 영구 모듈강화(M6)에서 쓰는 이 함체의 아키타입 — 데이터 없으면 빈 문자열(보너스 없음으로 처리됨)
    public string GetHullArchetype()
    {
        ModuleData moduleData = DataManager.Instance.m_dataTableModule.GetModuleDataFromTable(m_moduleHullInfo.moduleSubType);
        return moduleData != null ? moduleData.hullArchetype : "";
    }

    // Hull 초기화 (기존 모듈 재사용 가능)
    // statOverride: 성능포인트 프리셋 기반 스폰 시 테이블 값 대신 사용할 계산값(체력/수리력/슬롯별 공격력). null이면 기존처럼 테이블값 그대로 사용
    public void InitializeModuleHull(ModuleHullInfo moduleHullInfo, List<ModuleBase> savedModules, ShipFinalStats? statOverride = null)
    {
        m_moduleHullInfo = moduleHullInfo;
        m_moduleSlot = null;

        // 서버 데이터로부터 완전한 모듈 데이터 복원
        ModuleData moduleData = DataManager.Instance.m_dataTableModule.GetModuleDataFromTable(moduleHullInfo.moduleSubType);
        if (moduleData == null) return;

        // 아키타입 단위 영구 모듈강화(M6) — 이 함체의 아키타입 기준 바디 레벨(최소 1)에 해당하는 레벨 행(hull_{tier}_{archetype}_{level})의 체력/수리력을 그대로 사용
        int archetypeLevel = ArchetypeUpgradeLevelLookup.GetLevel(ResolveOwnerFleet(), moduleData.hullArchetype, EModuleType.hull);
        string levelKey = CommonUtility.BuildHullArchetypeLevelKey(moduleHullInfo.moduleSubType, archetypeLevel);
        ModuleData levelModuleData = DataManager.Instance.m_dataTableModule.GetModuleDataFromTable(levelKey);
        float levelHealth = levelModuleData != null ? levelModuleData.health : moduleData.health;
        float levelRepair = levelModuleData != null ? levelModuleData.repair : moduleData.repair;
        SetModuleLevel(archetypeLevel);

        // 복원된 데이터로 초기화 — 체력/수리력은 프리셋 계산값 있으면 그걸로 대체, 없으면 레벨 행 값
        m_baseHealthMax = statOverride?.health ?? levelHealth;
        m_healthMax = m_baseHealthMax;
        // 항상 만피로 시작 — 손상 상태 복구는 함대 체력 비율 스냅샷(shipHealthRatios → ApplyHealthRatio)이 스폰 후에 덮어씀
        m_health = m_healthMax;

        m_attack = 0.0f; // Hull은 직접 공격하지 않음

        // Hull 전용 능력치
        m_baseRepair = statOverride?.repair ?? levelRepair;
        m_repair = m_baseRepair;
        m_speed  = moduleData.speed; // 선회력(turnRate) 반영은 후속 작업

        // 함대 정보 자동 설정
        AutoDetectFleetInfo();

        // 보상카드 지속버프(내 함대만 배율 1 이상) 반영 — m_healthMax를 여기서 처음 세팅, m_health도 그만큼 같이 늘려줌
        RefreshRewardCardBuff();

        // Zone 적 함선일 때 체력에 배율 적용 (프리셋 스폰은 배율 1.0 고정이라 실질적으로 no-op)
        if (m_ownerFleet != null && m_ownerFleet.IsZoneEnemy == true)
        {
            m_health    *= m_ownerShip.m_healthMultiplier;
            m_healthMax *= m_ownerShip.m_healthMultiplier;
            m_repair    *= m_ownerShip.m_healthMultiplier;
        }

        CollectAndSortModuleSlots();

        // savedModules가 있으면 먼저 재배치
        if (savedModules != null && savedModules.Count > 0)
            RestoreSavedModules(savedModules);

        // 빈 슬롯에 서버 정보대로 모듈 생성 (savedModules 유무와 관계없이)
        CreateMissingModules(moduleHullInfo, statOverride);

    }

#if UNITY_EDITOR
    [ContextMenu("Bake Hit Points")]
    private void BakeHitPoints()
    {
        m_hitPoints.Clear();

        Transform pointsRoot = transform.Find("Points");
        if (pointsRoot == null)
        {
            Debug.LogError($"[{name}] Points 자식을 찾을 수 없습니다.");
            return;
        }

        Bounds bounds = CommonUtility.CalculateRendererBounds(transform, excludeParticles: true, excludeTrails: true, excludeDisabled: false);
        Vector3 center = bounds.center;

        MeshCollider meshCollider = GetComponentInChildren<MeshCollider>();
        if (meshCollider == null)
        {
            Debug.LogError($"[{name}] MeshCollider를 찾을 수 없습니다.");
            return;
        }

        int raycastHits = 0;
        foreach (Transform point in pointsRoot)
        {
            Vector3 origin = point.position;
            Vector3 dir = (center - origin).normalized;
            float maxDist = Vector3.Distance(origin, center);

            Vector3 worldHitPoint;
            Ray ray = new Ray(origin, dir);
            if (meshCollider.Raycast(ray, out RaycastHit hit, maxDist))
            {
                // 충돌 지점에서 중심까지 남은 거리의 비율로 depth 계산 → 부위마다 균일
                float distHitToCenter = Vector3.Distance(hit.point, center);
                float depth = distHitToCenter * k_hitPenetrationRatio;
                worldHitPoint = hit.point + dir * depth;
                raycastHits++;
            }
            else
            {
                // 레이 미스 시 Point에서 중심 방향으로 maxDist * ratio 만큼 들어간 지점으로 폴백
                float depth = maxDist * k_hitPenetrationRatio;
                worldHitPoint = origin + dir * depth;
            }

            m_hitPoints.Add(transform.InverseTransformPoint(worldHitPoint));
        }

        UnityEditor.EditorUtility.SetDirty(this);
        Debug.Log($"[{name}] HitPoints 베이킹 완료: {m_hitPoints.Count}개 (레이캐스트 성공: {raycastHits}개)");
    }

    [HideInInspector] public bool bShowHitPointGizmos = true;
    private void OnDrawGizmos()
    {
        if (bShowHitPointGizmos == false) return;
        Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.9f);
        foreach (Vector3 local in m_hitPoints)
        {
            Vector3 world = transform.TransformPoint(local);
            Gizmos.DrawSphere(world, 0.04f);
        }
    }
#endif

    public Vector3 GetRandomHitPoint()
    {
        if (m_hitPoints.Count == 0) return transform.position;
        int idx = UnityEngine.Random.Range(0, m_hitPoints.Count);
        return transform.TransformPoint(m_hitPoints[idx]);
    }

    // 베이킹된 피격 지점 중 worldFrom에서 가장 가까운 지점 — 물리 쿼리 없이 함체 표면 근처의 명중 위치를 구함(함재기 즉시타격용)
    public Vector3 GetClosestHitPoint(Vector3 worldFrom)
    {
        if (m_hitPoints.Count == 0) return transform.position;

        Vector3 closestWorld = transform.TransformPoint(m_hitPoints[0]);
        float closestSqrDist = (closestWorld - worldFrom).sqrMagnitude;
        for (int i = 1; i < m_hitPoints.Count; i++)
        {
            Vector3 candidateWorld = transform.TransformPoint(m_hitPoints[i]);
            float candidateSqrDist = (candidateWorld - worldFrom).sqrMagnitude;
            if (candidateSqrDist < closestSqrDist)
            {
                closestSqrDist = candidateSqrDist;
                closestWorld = candidateWorld;
            }
        }
        return closestWorld;
    }

    // 슬롯에 실제 모듈(Beam/Missile/Hangar)이 "활성 상태로" 배치된 경우만 true — 비활성화된 모듈(편집 중 숨겨둔 원본 등)은 미설치로 취급
    private bool HasRealModule(ModuleSlot slot)
    {
        foreach (Transform child in slot.transform)
        {
            if (child.gameObject.activeSelf == false) continue;
            ModuleBase module = child.GetComponent<ModuleBase>();
            if (module != null && module is ModulePlaceholder == false)
                return true;
        }
        return false;
    }

    // 슬롯의 Placeholder를 비활성화
    private void DisablePlaceholderIfExists(ModuleSlot slot)
    {
        ModulePlaceholder placeholder = slot.GetComponentInChildren<ModulePlaceholder>(true);
        if (placeholder != null)
            placeholder.gameObject.SetActive(false);
    }

    // 저장된 모듈을 슬롯에 재배치
    private void RestoreSavedModules(List<ModuleBase> savedModules)
    {
        SpaceShip myShip = GetSpaceShip();
        SpaceFleet myFleet = myShip != null ? myShip.m_ownerFleet : null;

        foreach (var module in savedModules)
        {
            EModuleType moduleType = module.GetModuleType();
            int oldSlotIndex = module.GetModuleSlotIndex();

            // 새 body에서 같은 타입과 인덱스의 슬롯 찾기
            ModuleSlot targetSlot = FindModuleSlot(moduleType, oldSlotIndex);

            if (targetSlot != null && !HasRealModule(targetSlot))
            {
                // 기존 placeholder 비활성화 후 모듈 배치
                DisablePlaceholderIfExists(targetSlot);
                module.transform.SetParent(targetSlot.transform);
                module.transform.localPosition = Vector3.zero;
                module.transform.localRotation = Quaternion.identity;
                module.transform.localScale = Vector3.one;
                module.gameObject.SetActive(true);

                // 모듈의 슬롯 참조 업데이트
                module.m_moduleSlot = targetSlot;

                // 모듈의 함대 정보 재설정 (부모가 바뀌었으므로)
                if (myShip != null && myFleet != null)
                    module.SetFleetInfo(myFleet, myShip);

                // 새 body로 부모 참조 갱신 및 이 body의 무기/함재기 리스트에 재등록
                // (RemoveMissile/RemoveHangar 등이 옛 body가 아닌 새 body를 대상으로 동작하도록)
                if (module is ModuleBeam beam)
                {
                    beam.SetParentBody(this);
                    AddBeam(beam);
                }
                else if (module is ModuleMissile missile)
                {
                    missile.SetParentBody(this);
                    AddMissile(missile);
                }
                else if (module is ModuleHangar hangar)
                {
                    hangar.SetParentBody(this);
                    AddHangar(hangar);
                }

                // 코루틴 재시작 (각 모듈에서 필요시 override)
                module.RestartCoroutines();

            }
            else
            {
                // 새 body가 지원하지 않는 슬롯 (다운그레이드 시 정상 경로)
                Destroy(module.gameObject);
            }
        }
    }
    
    // 서버 정보에 있지만 재배치되지 못한 모듈들을 생성
    // statOverride: 성능포인트 프리셋 기반 스폰 시 슬롯별(beamInfo.slotIndex 기준) 공격력 계산값 — null이면 기존처럼 테이블값 사용
    private void CreateMissingModules(ModuleHullInfo bodyInfo, ShipFinalStats? statOverride = null)
    {
        // Beam 생성
        if (bodyInfo.beams != null)
        {
            foreach (var beamInfo in bodyInfo.beams)
            {
                ModuleSlot slot = FindModuleSlot(beamInfo.moduleType, beamInfo.slotIndex);
                if (slot != null && !HasRealModule(slot))
                {
                    DisablePlaceholderIfExists(slot);
                    float? attackOverride = GetSlotAttackOverride(statOverride?.beamAttacks, beamInfo.slotIndex);
                    float? attackCoolOverride = GetSlotAttackOverride(statOverride?.beamAttackCools, beamInfo.slotIndex);
                    InitializeBeam(beamInfo, attackOverride, attackCoolOverride);
                }
            }
        }

        // Missile 생성
        if (bodyInfo.missiles != null)
        {
            foreach (var missileInfo in bodyInfo.missiles)
            {
                ModuleSlot slot = FindModuleSlot(missileInfo.moduleType, missileInfo.slotIndex);
                if (slot != null && !HasRealModule(slot))
                {
                    DisablePlaceholderIfExists(slot);
                    float? attackOverride = GetSlotAttackOverride(statOverride?.missileAttacks, missileInfo.slotIndex);
                    float? attackCoolOverride = GetSlotAttackOverride(statOverride?.missileAttackCools, missileInfo.slotIndex);
                    float? silenceTimeOverride = GetSlotAttackOverride(statOverride?.missileSilenceTimes, missileInfo.slotIndex);
                    InitializeMissile(missileInfo, attackOverride, attackCoolOverride, silenceTimeOverride);
                }
            }
        }

        // 행거 생성
        if (bodyInfo.hangars != null)
        {
            foreach (var hangarInfo in bodyInfo.hangars)
            {
                ModuleSlot slot = FindModuleSlot(hangarInfo.moduleType, hangarInfo.slotIndex);
                if (slot != null && !HasRealModule(slot))
                {
                    DisablePlaceholderIfExists(slot);
                    float? shipAttackOverride = GetSlotAttackOverride(statOverride?.hangarShipAttacks, hangarInfo.slotIndex);
                    float? fighterAttackOverride = GetSlotAttackOverride(statOverride?.hangarFighterAttacks, hangarInfo.slotIndex);
                    float? airHealthOverride = GetSlotAttackOverride(statOverride?.hangarHealths, hangarInfo.slotIndex);
                    float? airAmmoOverride = GetSlotAttackOverride(statOverride?.hangarAmmos, hangarInfo.slotIndex);
                    float? airDisruptOverride = GetSlotAttackOverride(statOverride?.hangarAirDisrupts, hangarInfo.slotIndex);
                    InitializeHangar(hangarInfo, shipAttackOverride, fighterAttackOverride, airHealthOverride, airAmmoOverride, airDisruptOverride);
                }
            }
        }

        // 실제 모듈이 없는 슬롯의 Placeholder 초기화
        FillEmptySlotsWithPlaceholders();

        // 실드 — 슬롯/3D 배치 없이 논리적으로만 존재하는 자식 컴포넌트
        InitializeShield(bodyInfo.shieldModuleSubType);

        // 요격체 — 슬롯/3D 배치 없이 논리적으로만 존재하는 자식 컴포넌트(실제 요격체 유닛은 ModuleInterceptor가 별도 스폰)
        InitializeInterceptor(bodyInfo.interceptorModuleSubType);
    }

    public void InitializeShield(string shieldSubTypeName)
    {
        if (m_shield == null)
        {
            GameObject shieldObj = new GameObject("ModuleShield");
            shieldObj.transform.SetParent(transform, false);
            m_shield = shieldObj.AddComponent<ModuleShield>();
        }

        m_shield.SetFleetInfo(m_ownerFleet, m_ownerShip);
        m_shield.InitializeModuleShield(shieldSubTypeName);
    }

    public void InitializeInterceptor(string interceptorSubTypeName)
    {
        if (m_interceptor == null)
        {
            GameObject interceptorObj = new GameObject("ModuleInterceptor");
            interceptorObj.transform.SetParent(transform, false);
            m_interceptor = interceptorObj.AddComponent<ModuleInterceptor>();
        }

        m_interceptor.SetFleetInfo(m_ownerFleet, m_ownerShip);
        m_interceptor.InitializeModuleInterceptor(interceptorSubTypeName);
    }

    // 프리셋 계산값 배열에서 slotIndex에 해당하는 값을 안전하게 조회 (범위 밖/null이면 override 없음)
    private float? GetSlotAttackOverride(float[] attackArray, int slotIndex)
    {
        if (attackArray == null || slotIndex < 0 || slotIndex >= attackArray.Length) return null;
        return attackArray[slotIndex];
    }

    // 무기 프리팹 이름 — 데이터에 modulePrefabName이 있으면(적 전용 무기 행이 같은 티어의 플레이어 프리팹을 공유) 그 이름, 없으면 서브타입 그대로
    private static string ResolveWeaponPrefabName(ModuleInfo moduleInfo)
    {
        ModuleData moduleData = DataManager.Instance.m_dataTableModule.GetModuleDataFromTable(moduleInfo.moduleSubType);
        bool hasPrefabOverride = moduleData != null && string.IsNullOrEmpty(moduleData.modulePrefabName) == false;
        return hasPrefabOverride == true ? moduleData.modulePrefabName : moduleInfo.moduleSubType;
    }

    public void InitializeBeam(ModuleInfo moduleInfo, float? attackOverride = null, float? attackCoolOverride = null)
    {
        GameObject modulePrefab = ObjectManager.Instance.LoadShipModulePrefab(moduleInfo.moduleType.ToString(), ResolveWeaponPrefabName(moduleInfo));
        if (modulePrefab == null) return;
        ModuleSlot targetSlot = FindModuleSlot(moduleInfo.moduleType, moduleInfo.slotIndex);
        if (targetSlot == null) return;
        if (HasRealModule(targetSlot)) return;

        GameObject beamObj = Instantiate(modulePrefab, targetSlot.transform.position, targetSlot.transform.rotation);
        beamObj.transform.SetParent(targetSlot.transform);
        beamObj.transform.localScale = Vector3.one;

        ModuleBeam moduleBeam = beamObj.GetComponent<ModuleBeam>();
        if (moduleBeam == null)
            moduleBeam = beamObj.AddComponent<ModuleBeam>();

        moduleBeam.InitializeModuleBeam(moduleInfo, this, targetSlot, attackOverride, attackCoolOverride);
    }

    public void InitializeMissile(ModuleInfo moduleInfo, float? attackOverride = null, float? attackCoolOverride = null, float? silenceTimeOverride = null)
    {
        GameObject modulePrefab = ObjectManager.Instance.LoadShipModulePrefab(moduleInfo.moduleType.ToString(), ResolveWeaponPrefabName(moduleInfo));
        if (modulePrefab == null) return;
        ModuleSlot targetSlot = FindModuleSlot(moduleInfo.moduleType, moduleInfo.slotIndex);
        if (targetSlot == null) return;
        if (HasRealModule(targetSlot)) return;

        GameObject missileObj = Instantiate(modulePrefab, targetSlot.transform.position, targetSlot.transform.rotation);
        missileObj.transform.SetParent(targetSlot.transform);
        missileObj.transform.localScale = Vector3.one;

        ModuleMissile moduleMissile = missileObj.GetComponent<ModuleMissile>();
        if (moduleMissile == null)
            moduleMissile = missileObj.AddComponent<ModuleMissile>();

        moduleMissile.InitializeModuleMissile(moduleInfo, this, targetSlot, attackOverride, attackCoolOverride, silenceTimeOverride);
    }

    public void InitializeHangar(ModuleInfo moduleInfo, float? shipAttackOverride = null, float? fighterAttackOverride = null, float? airHealthOverride = null, float? airAmmoOverride = null, float? airDisruptOverride = null)
    {
        GameObject modulePrefab = ObjectManager.Instance.LoadShipModulePrefab(moduleInfo.moduleType.ToString(), ResolveWeaponPrefabName(moduleInfo));
        if (modulePrefab == null)
        {
            Debug.LogWarning($"InitializeHangar: Cannot find module prefab - Level: {moduleInfo.moduleLevel}");
            return;
        }

        ModuleSlot targetSlot = FindModuleSlot(moduleInfo.moduleType, moduleInfo.slotIndex);
        if (targetSlot == null)
        {
            Debug.LogWarning($"InitializeHangar: Cannot find hangar slot {moduleInfo.slotIndex}");
            return;
        }

        if (HasRealModule(targetSlot))
        {
            Debug.LogWarning($"InitializeHangar: Hangar slot {moduleInfo.slotIndex} is already occupied");
            return;
        }

        GameObject hangarObj = Instantiate(modulePrefab, targetSlot.transform.position, targetSlot.transform.rotation);
        hangarObj.transform.SetParent(targetSlot.transform);
        hangarObj.transform.localScale = Vector3.one;

        ModuleHangar moduleHangar = hangarObj.GetComponent<ModuleHangar>();
        if (moduleHangar == null)
            moduleHangar = hangarObj.AddComponent<ModuleHangar>();

        moduleHangar.InitializeModuleHangar(moduleInfo, this, targetSlot, shipAttackOverride, fighterAttackOverride, airHealthOverride, airAmmoOverride, airDisruptOverride);
    }

    public void CollectAndSortModuleSlots()
    {
        m_moduleSlots.Clear();

        // 이 바디의 자식들로부터 모든 ModuleSlot 수집
        ModuleSlot[] childSlots = GetComponentsInChildren<ModuleSlot>();
        m_moduleSlots.AddRange(childSlots);

        // 모듈 타입별, 슬롯 인덱스별로 정렬
        m_moduleSlots.Sort((slot1, slot2) =>
        {
            int typeComparison = slot1.m_moduleSlotInfo.moduleType.CompareTo(slot2.m_moduleSlotInfo.moduleType);
            if (typeComparison != 0)
                return typeComparison;
            return slot1.m_moduleSlotInfo.slotIndex.CompareTo(slot2.m_moduleSlotInfo.slotIndex);
        });
    }

    private void FillEmptySlotsWithPlaceholders()
    {
        foreach (ModuleSlot slot in m_moduleSlots)
        {
            // 실제 모듈이 이미 있는 슬롯은 건너뜀
            if (HasRealModule(slot))
                continue;

            ShowPlaceholderForSlot(slot);
        }
    }

    // 슬롯 1개의 Placeholder를 찾아 활성화 — SetModuleSlotState(런타임 프리뷰 해제)에서도 재사용
    private void ShowPlaceholderForSlot(ModuleSlot slot)
    {
        ModulePlaceholder modulePlaceholder = slot.GetComponentInChildren<ModulePlaceholder>(true);
        if (modulePlaceholder == null)
        {
            Debug.LogWarning($"ShowPlaceholderForSlot: No placeholder in slot {slot.m_moduleSlotInfo.slotIndex}");
            return;
        }

        modulePlaceholder.gameObject.SetActive(true);
        modulePlaceholder.InitializeModulePlaceholder(this, slot);
    }

    // 슬롯의 편집 시작 시점 원본(지금 활성 상태인 모듈, 없으면 null)을 기록 — 이미 기록돼 있으면 무시하고 최초 상태를 유지
    private void CaptureOriginalIfFirstTouch(ModuleSlot slot)
    {
        if (m_originalModuleBySlot == null)
            m_originalModuleBySlot = new Dictionary<ModuleSlot, ModuleBase>();
        if (m_originalModuleBySlot.ContainsKey(slot) == true) return;

        ModuleBase current = HasRealModule(slot) == true ? slot.GetComponentInChildren<ModuleBase>() : null;
        m_originalModuleBySlot[slot] = current; // 원래 비어있었으면 null 그대로 기록 — "건드렸다"는 사실 자체가 중요
    }

    // 슬롯 하나의 최종 상태(설치 여부/서브타입/강화 포인트)를 확정하는 유일한 진입점 — 지금 활성 상태가 뭐든 스스로 조사해서 목표 상태로 전이함.
    // 설치/해제/티어변경을 이 함수 하나로 처리하므로, 몇 번을 어떻게 호출해도 슬롯엔 항상 Placeholder 또는 모듈이 정확히 하나만 활성 상태로 남음
    // info: 편집 상태(서브타입 + 강화 포인트) — 모듈이 이 객체를 보관하므로 복사본을 만들어 사용
    public void SetModuleSlotState(EModuleType moduleType, int slotIndex, bool installed, ModuleInfo info)
    {
        string subType = info.moduleSubType;
        ModuleSlot slot = FindModuleSlot(moduleType, slotIndex);
        if (slot == null) return;

        CaptureOriginalIfFirstTouch(slot);

        ModuleBase original;
        m_originalModuleBySlot.TryGetValue(slot, out original); // null일 수 있음(원래 비어있었음)
        ModuleBase current = HasRealModule(slot) == true ? slot.GetComponentInChildren<ModuleBase>() : null;

        if (installed == false)
        {
            RemoveCurrentModule(current, original);
            ShowPlaceholderForSlot(slot);
            return;
        }

        if (current != null && current.GetModuleSubType() == subType)
        {
            // 이미 원하는 서브타입이 활성 상태 — 파괴/생성 없이 강화 포인트만 갱신
            ModuleInfo moduleInfo = CloneSlotModuleInfo(info, moduleType, slotIndex);
            ReinitializeExistingModule(current, moduleInfo, slot);
            return;
        }

        RemoveCurrentModule(current, original); // 서브타입이 다름 — 지금 있는 걸 정리(원본이면 숨김만, 아니면 파괴)

        if (original != null && original.GetModuleSubType() == subType)
        {
            // 되돌아온 티어가 원본과 같으면 새로 만들지 않고 원본을 재사용
            DisablePlaceholderIfExists(slot);
            ModuleInfo moduleInfo = CloneSlotModuleInfo(info, moduleType, slotIndex);
            ReinitializeExistingModule(original, moduleInfo, slot);
            original.gameObject.SetActive(true);
            return;
        }

        // InitializeBeam 등은 Placeholder를 알아서 꺼주지 않으므로(HasRealModule 가드가 Placeholder를 무시해 설치 자체는 막지 않음),
        // CreateMissingModules와 동일하게 설치 직전에 직접 꺼줘야 실제 모듈과 Placeholder가 같은 슬롯에 동시에 남지 않음
        DisablePlaceholderIfExists(slot);
        ModuleInfo newModuleInfo = CloneSlotModuleInfo(info, moduleType, slotIndex);
        if (moduleType == EModuleType.beam)
            InitializeBeam(newModuleInfo);
        else if (moduleType == EModuleType.missile)
            InitializeMissile(newModuleInfo);
        else if (moduleType == EModuleType.hangar)
            InitializeHangar(newModuleInfo);
    }

    // 지금 활성 상태인 모듈을 정리 — 원본이면 보존(비활성화만), 원본이 아니면(편집 중 새로 생성된 모듈) 파괴
    private void RemoveCurrentModule(ModuleBase current, ModuleBase original)
    {
        if (current == null) return;

        if (current == original)
        {
            current.gameObject.SetActive(false);
            return;
        }

        current.transform.SetParent(null); // Destroy가 실제 적용되기 전에도 HasRealModule이 즉시 false를 보도록 슬롯에서 먼저 떼어냄(같은 프레임 재설치 대비)
        Destroy(current.gameObject);
    }

    private ModuleInfo CloneSlotModuleInfo(ModuleInfo info, EModuleType moduleType, int slotIndex)
    {
        ModuleInfo moduleInfo = FleetComposition.CloneModuleInfo(info);
        moduleInfo.moduleType = moduleType;
        moduleInfo.slotIndex = slotIndex;
        return moduleInfo;
    }

    // 기존 컴포넌트를 파괴하지 않고 그대로 재사용하며 최신 ModuleInfo(강화 포인트 등)로 다시 초기화
    private void ReinitializeExistingModule(ModuleBase module, ModuleInfo moduleInfo, ModuleSlot slot)
    {
        if (module is ModuleBeam beam)
            beam.InitializeModuleBeam(moduleInfo, this, slot);
        else if (module is ModuleMissile missile)
            missile.InitializeModuleMissile(moduleInfo, this, slot);
        else if (module is ModuleHangar hangar)
            hangar.InitializeModuleHangar(moduleInfo, this, slot);
    }

    // CANCEL 전용 — 편집 대상이었던 슬롯 전부를 원본 상태로 되돌림(파괴/재생성 없이 보관해둔 원본을 그대로 재사용)
    public void RevertAllSlotsToOriginal()
    {
        if (m_originalModuleBySlot == null) return;

        foreach (KeyValuePair<ModuleSlot, ModuleBase> pair in m_originalModuleBySlot)
        {
            ModuleSlot slot = pair.Key;
            ModuleBase original = pair.Value;

            ModuleBase current = HasRealModule(slot) == true ? slot.GetComponentInChildren<ModuleBase>() : null;
            if (current != null && current != original)
            {
                current.transform.SetParent(null);
                Destroy(current.gameObject);
            }

            if (original != null)
            {
                DisablePlaceholderIfExists(slot);
                original.gameObject.SetActive(true);
            }
            else
            {
                ShowPlaceholderForSlot(slot);
            }
        }

        m_originalModuleBySlot.Clear();
    }

    // Beam 추가
    public void AddBeam(ModuleBeam beam)
    {
        if (m_moduleHullInfo.beams.Contains(beam.m_moduleInfo) == false)
            m_moduleHullInfo.beams.Add(beam.m_moduleInfo);

        if (m_beams.Contains(beam) == false)
            m_beams.Add(beam);
    }

    // Missile 추가
    public void AddMissile(ModuleMissile missile)
    {
        if (m_moduleHullInfo.missiles.Contains(missile.m_moduleInfo) == false)
            m_moduleHullInfo.missiles.Add(missile.m_moduleInfo);

        if (m_missiles.Contains(missile) == false)
            m_missiles.Add(missile);
    }

    // 행거 추가
    public void AddHangar(ModuleHangar hangar)
    {
        if (m_moduleHullInfo.hangars.Contains(hangar.m_moduleInfo) == false)
            m_moduleHullInfo.hangars.Add(hangar.m_moduleInfo);

        if (!m_hangars.Contains(hangar))
            m_hangars.Add(hangar);
    }

    // 무기 제거
    public void RemoveBeam(ModuleBeam beam, bool bRemoveFromInfo = false)
    {
        if( bRemoveFromInfo == true)
            m_moduleHullInfo.beams.Remove(beam.m_moduleInfo);
        m_beams.Remove(beam);
    }

    public void RemoveMissile(ModuleMissile missile, bool bRemoveFromInfo = false)
    {
        if( bRemoveFromInfo == true)
            m_moduleHullInfo.missiles.Remove(missile.m_moduleInfo);
        m_missiles.Remove(missile);
    }

    // 행거 제거
    public void RemoveHangar(ModuleHangar hangar, bool bRemoveFromInfo = false)
    {
        if( bRemoveFromInfo == true)
            m_moduleHullInfo.hangars.Remove(hangar.m_moduleInfo);
        m_hangars.Remove(hangar);
    }

    private List<ModuleInfo> CopyModuleInfoList(List<ModuleInfo> source)
    {
        if (source == null) return new List<ModuleInfo>();
        var copy = new List<ModuleInfo>(source.Count);
        for (int i = 0; i < source.Count; i++)
        {
            var s = source[i];
            copy.Add(new ModuleInfo
            {
                moduleType    = s.moduleType,
                moduleSubType = s.moduleSubType,
                moduleLevel   = s.moduleLevel,
                hullIndex     = s.hullIndex,
                slotIndex     = s.slotIndex,
            });
        }
        return copy;
    }

    // 특정 타입과 인덱스의 슬롯 찾기
    public ModuleSlot FindModuleSlot(EModuleType moduleType, int slotIndex)
    {
        return m_moduleSlots.FirstOrDefault(slot => 
            slot.m_moduleSlotInfo.moduleType == moduleType
            && slot.m_moduleSlotInfo.slotIndex == slotIndex
            );
    }

    // moduleTypePacked와 slotIndex로 특정 모듈 찾기
    public ModuleBase FindModule(EModuleType moduleType, int slotIndex)
    {
        ModuleSlot slot = FindModuleSlot(moduleType, slotIndex);
        if (slot == null) return null;

        // Placeholder는 실제 모듈이 아니므로 제외 — 전투 타겟팅 등 "실제 설치된 모듈"만 찾아야 하는 일반 호출부용
        if (HasRealModule(slot) == true)
            return slot.GetComponentInChildren<ModuleBase>();

        return null;
    }

    // FindModule과 동일하지만 Placeholder도 포함해서 반환 — 선택 하이라이트(SelectedModuleVisual) 전용.
    // 빈 슬롯도 그 슬롯의 Placeholder 위치에 하이라이트를 보여줘야 하므로 별도로 둠 — 전투/타겟팅 등 일반 로직에는 쓰지 말 것
    public ModuleBase FindModuleOrPlaceholder(EModuleType moduleType, int slotIndex)
    {
        ModuleSlot slot = FindModuleSlot(moduleType, slotIndex);
        if (slot == null) return null;

        return slot.GetComponentInChildren<ModuleBase>();
    }

    public void SetTarget(ModuleHull target)
    {
        foreach (ModuleSlot slot in m_moduleSlots)
        {
            if (slot != null && slot.transform.childCount > 0)
            {
                ModuleBeam beam = slot.GetComponentInChildren<ModuleBeam>();
                if (beam != null)
                {
                    beam.SetTarget(target);
                    continue;
                }

                ModuleMissile missile = slot.GetComponentInChildren<ModuleMissile>();
                if (missile != null)
                {
                    missile.SetTarget(target);
                    continue;
                }

                ModuleHangar hangar = slot.GetComponentInChildren<ModuleHangar>();
                if (hangar != null)
                {
                    hangar.SetTarget(target);
                    continue;
                }
            }
        }
    }

    public override void TakeDamage(float damage)
    {
        bool wasAlive = m_health > 0;
        base.TakeDamage(damage);

        // 살아있다가 죽는 시점에만 발동 — 이미 0인 상태에서 중복 발동 방지
        if (wasAlive == true && m_health <= 0)
        {
            EventManager.Trigger_ModuleHullDestroyed(this);

            bool isEnemyHull = m_ownerFleet != null && ObjectManager.Instance.IsEnemyOfMyTeam(m_ownerFleet) == true;
            if (isEnemyHull == true)
                BattleStatTracker.AddEnemyShipKill();

            // 모든 슬롯의 모듈 비활성화
            foreach (ModuleSlot slot in m_moduleSlots)
            {
                if (slot != null && slot.transform.childCount > 0)
                {
                    ModuleBase module = slot.GetComponentInChildren<ModuleBase>();
                    if (module != null)
                        module.gameObject.SetActive(false);
                }
            }
        }
    }

    // Body의 능력치 프로파일 계산
    public override CapabilityProfile GetModuleCapabilityProfile(bool bByInfo)
    {
        if (bByInfo == true) return CommonUtility.GetBodyCapabilityProfile(m_moduleHullInfo);

        CapabilityProfile stats = new CapabilityProfile();
        if (m_health <= 0) return stats;

        // Body 자체의 능력치
        stats.health = m_health;
        stats.repair = m_repair;
        stats.speed  = m_speed;

        // 모든 슬롯의 모듈들을 순회하며 능력치 합산
        foreach (ModuleSlot slot in m_moduleSlots)
        {
            if (slot != null && slot.transform.childCount > 0)
            {
                ModuleBase module = slot.GetComponentInChildren<ModuleBase>();
                if (module != null)
                {
                    CapabilityProfile moduleStats = module.GetModuleCapabilityProfile(false);
                    stats.totalWeapons += moduleStats.totalWeapons;
                    stats.beamAttack += moduleStats.beamAttack;
                    stats.missileAttack += moduleStats.missileAttack;
                    stats.health += moduleStats.health;
                    stats.speed += moduleStats.speed;
                    stats.airAttack += moduleStats.airAttack;
                    stats.airCount += moduleStats.airCount;
                }
            }
        }

        return stats;
    }

    // 체력 비율 반환
    public float GetHealthRatio()
    {
        return m_healthMax > 0 ? m_health / m_healthMax : 0f;
    }

    // 초당 수리량 — 지원 능력(아군 수리)의 수리력 합산에 사용
    public float GetRepair()
    {
        return m_repair;
    }

    // 이번 수리 틱에 실제로 회복될 양(수리력과 부족한 체력 중 작은 값) — 수리 전술 비용을 회복 전에 계산하기 위해 ApplyRepairTick과 같은 식을 씀
    public float GetRepairTickAmount()
    {
        float missingHealth = Mathf.Max(0f, m_healthMax - m_health);
        return Mathf.Min(m_repair, missingHealth);
    }

    // 패시브(체력회복 +N%) 미반영 원본 수리력 — 수리 비용은 늘어난 회복량을 빼고 이 값 기준으로 매김
    public float GetBaseRepair()
    {
        return m_baseRepair;
    }

    // 전술 토글(수리) ON 상태에서 UIPanelBattle.Co_DrainResource가 1초 간격으로 호출 — m_repair는 이미 초당 단위라 deltaTime 계산 불필요
    // 실제로 회복된 양을 반환(최대 체력에서 잘린 만큼 제외)
    public float ApplyRepairTick()
    {
        float beforeHealth = m_health;
        m_health = Mathf.Min(m_healthMax, m_health + m_repair);
        float healedAmount = m_health - beforeHealth;
        return healedAmount;
    }

    // 영구 상품 perm_hull_health 체력 가산 — 내 함대의 첫 바디(함선당 1회)에만, PVP 전투 중에는 제외(탐사 전투 전용)
    private float GetIapHullHealthBonus()
    {
        if (m_ownerFleet == null || m_ownerFleet.m_fleetSource != EFleetSource.fleet_source_player) return 0f;
        if (m_ownerFleet.m_fleetState == EUnitState.BattlePvp) return 0f;
        if (GetModuleHullIndex() != 0) return 0f;

        Commander commander = DataManager.Instance.m_currentCommander;
        if (commander == null || commander.HasPermanentProduct(IAPManager.PRODUCT_PERM_HULL_HEALTH) == false) return 0f;
        return IAPManager.k_permHullHealthBonus;
    }

    // 보상카드 지속버프 배율이 바뀔 때마다(카드 선택/런 종료 초기화) 호출 — 이 바디의 체력과 하위 무기 모듈들을 모두 갱신
    public void RefreshRewardCardBuff()
    {
        float oldHealthMax = m_healthMax;
        // 최대체력 = (원본 + 영구상품 체력 가산) × 보상카드 배율 × 아키타입 패시브 배율(체력 +N%, 함대 범위는 그 아키타입 함선이 살아있을 때만)
        float passiveHealthMultiplier = 1f + GetPassiveEffect(HullArchetypePassiveEffects.k_shipHealthPercent) / 100f;
        float iapHealthBonus = GetIapHullHealthBonus();
        float baseHealthWithIap = m_baseHealthMax + iapHealthBonus;
        m_healthMax = baseHealthWithIap * GetRewardCardBuffMultiplier(ECardEffectType.Buff_ShipHealth) * passiveHealthMultiplier;
        // 최대체력이 늘어난 만큼 현재체력도 같이 늘려줌(그 자리에서 즉시 회복은 아님). 지원 함선 파괴 등으로 최대체력이 줄면 현재체력은 최대치로만 잘라내고 깎지 않음(체력 0으로 죽는 일 방지)
        float healthMaxDelta = m_healthMax - oldHealthMax;
        if (healthMaxDelta > 0f)
            m_health = Mathf.Clamp(m_health + healthMaxDelta, 0f, m_healthMax);
        else if (healthMaxDelta < 0f)
            m_health = Mathf.Min(m_health, m_healthMax);

        // 체력회복 +N%(패시브) — 패시브를 받는 함대(내 함대/PVP 상대)만. 존 적 함대는 생성 시 배율이 따로 적용돼 건드리지 않음
        bool hasPassiveSource = m_ownerFleet != null && m_ownerFleet.HasPassiveSource();
        if (hasPassiveSource == true)
        {
            float passiveRegenMultiplier = 1f + GetPassiveEffect(HullArchetypePassiveEffects.k_healthRegenPercent) / 100f;
            m_repair = m_baseRepair * passiveRegenMultiplier;
        }

        // 실드 게이지/회복 패시브 반영
        if (m_shield != null)
            m_shield.RefreshPassiveStats();

        foreach (ModuleBeam beam in m_beams)
            if (beam != null) beam.RefreshRewardCardBuff();
        foreach (ModuleMissile missile in m_missiles)
            if (missile != null) missile.RefreshRewardCardBuff();
    }

}
