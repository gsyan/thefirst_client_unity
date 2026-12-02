// 함체(ModuleData, body) → 스탯 표시 항목 리스트 변환 — 배치가능 함체 클릭 시 뜨는 UIPopupConfirm(stat 섹션)과 함대편성 성능 컬럼(UIPanelFleet)이 공유
// 게이지 없이 라벨 : 값 텍스트로만 표시(만렙 기준이 임의값이라 게이지로는 의미가 애매함)
// 빔/미사일/격납고처럼 슬롯이 여러 개인 카테고리는 슬롯 수와 무관하게 항목 수를 고정하기 위해 종합 표시한다
// - 공격력 합산으로 흡수 가능한 스탯(슬롯별 공격력)은 전체 합산 1줄로 압축(쿨다운은 미반영)
// - 합산으로 흡수 불가능한 스탯(탄약/체력/침묵시간/교란 등)은 슬롯 간 최소~최대 범위로 압축
using System.Collections.Generic;
using UnityEngine;

public struct ShipStatRowEntry
{
    public string label;
    public float value;                 // isNumericValue == true 전용 — F1 포맷으로 표시
    public string rawValueText;         // isNumericValue == false 전용 — 이미 포맷된 텍스트 그대로 표시
    public bool isNumericValue;         // true: 값+버프증감(SetStatRow), false: 텍스트 그대로(SetValueOnly)
    public float compareValue;          // 표시 방식과 무관하게 항상 채워지는 순수 수치 — 함체 비교(diff) 계산 전용
    public bool hasCompareValue;        // 슬롯 여러 개를 min~max 범위로 압축한 항목은 단일 수치가 아니라 비교 불가 — false
    public string buffDiffText;         // isNumericValue == true 전용, 보상카드 버프로 늘어난 만큼(리치텍스트 색상 포함, 예: "<color=#4CD97B>(+12.0)</color>") — 버프 없으면 null
}

public static class ShipStatGaugeBuilder
{
    // actualModules를 생략하면(null) 빈 로드아웃(전 슬롯 미장착)을 그대로 씀 — 함체 후보 목록/비교 미리보기용
    // actualModules를 넘기면 그 함선이 실제로 장착한 모듈 구성(로드아웃)을 반영 — 배치된 함선의 현재 성능 표시용
    // healthMultiplier/attackMultiplier는 Zone 적 함대 열람 시에만 1이 아님 — ModuleBeam/Body/Hangar.cs의 Zone 배율 적용 규칙과 반드시 동일하게 유지할 것
    // (체력/수리력=healthMultiplier, 공격력 계열=attackMultiplier, 선회력은 배율 미적용)
    // applyBuffs를 넘기면 보상카드 지속버프 배율을 표시값에만 반영(배열 mutate 없이 스칼라만 스케일) — 존 런 중 대치 화면 전용, 그 외 호출부는 null 유지
    // includeBodyStats=false면 Health/TurnRate/Repair(함체 전용 스탯)를 뺌 — 슬롯 1개짜리 단일 모듈 뷰(UIShipLoadoutEditorView)에서 사용
    // upgradeArchetype: 내 함선/내 함대 후보 열람 때만 함체 아키타입을 넘겨 아키타입 강화 레벨 수치를 표시 — 적 함대 열람은 null(강화 없음)
    public static List<ShipStatRowEntry> Build(ModuleData hullData, ModuleHullInfo actualModules = null, float healthMultiplier = 1f, float attackMultiplier = 1f, RewardCardSessionState applyBuffs = null, bool includeBodyStats = true, string upgradeArchetype = null)
    {
        DataTableModule moduleTable = DataManager.Instance.m_dataTableModule;

        ShipStatFormulaSettings formula = DataManager.Instance.m_dataTableConfig.gameSettings.shipStatFormula;
        ShipStatAllocation allocation = ShipStatAllocation.BuildFromModuleHullInfo(formula.maxModuleSlots, actualModules);
        ShipFinalStats stats = ShipStatCalculator.Calculate(allocation, formula, hullData, moduleTable, upgradeArchetype);

        List<ShipStatRowEntry> entries = new();

        LocalizationManager loc = LocalizationManager.Instance;

        // 보상카드 지속버프 배율 — applyBuffs가 null이면 전부 1(버프 없음)
        float healthBuffMult = applyBuffs != null ? applyBuffs.GetMultiplier(ECardEffectType.Buff_ShipHealth) : 1f;
        // 연사속도(FireRate) 버프는 쿨다운만 줄일 뿐 슬롯별 공격력 합산값엔 영향이 없으므로 반영하지 않음
        float beamDpsBuffMult = applyBuffs != null ? applyBuffs.GetMultiplier(ECardEffectType.Buff_BeamAttack) : 1f;
        float missileDpsBuffMult = applyBuffs != null ? applyBuffs.GetMultiplier(ECardEffectType.Buff_MissileAttack) : 1f;
        float hangarShipDpsBuffMult = applyBuffs != null ? applyBuffs.GetMultiplier(ECardEffectType.Buff_HangarAttackToShip) : 1f;
        float hangarFighterDpsBuffMult = applyBuffs != null ? applyBuffs.GetMultiplier(ECardEffectType.Buff_HangarAttackToFighter) : 1f;

        // 아키타입 패시브(능력치 배율) — 내 함선/내 함대 후보 열람(upgradeArchetype 지정)일 때만 표시값에 반영. 함대 편성에 배치된 아키타입 기준의 계획값
        // (전투 중 생존 여부와 무관). 실제 전투/스폰 값은 모듈이 같은 효과로 따로 계산하며 이 표시는 스폰 수치에 영향을 주지 않음
        float passiveRepairMult = 1f;
        float passiveShieldGaugeMult = 1f;
        float passiveShieldRegenMult = 1f;
        if (string.IsNullOrEmpty(upgradeArchetype) == false)
        {
            List<string> plannedFleetArchetypes = HullArchetypePassiveEffects.GetPlannedFleetArchetypes(upgradeArchetype);
            healthBuffMult *= HullArchetypePassiveEffects.GetPlannedMultiplier(upgradeArchetype, plannedFleetArchetypes, HullArchetypePassiveEffects.k_shipHealthPercent);
            beamDpsBuffMult *= HullArchetypePassiveEffects.GetPlannedMultiplier(upgradeArchetype, plannedFleetArchetypes, HullArchetypePassiveEffects.k_beamAttackPercent);
            missileDpsBuffMult *= HullArchetypePassiveEffects.GetPlannedMultiplier(upgradeArchetype, plannedFleetArchetypes, HullArchetypePassiveEffects.k_missileAttackPercent);
            float hangarPassiveMult = HullArchetypePassiveEffects.GetPlannedMultiplier(upgradeArchetype, plannedFleetArchetypes, HullArchetypePassiveEffects.k_hangarAttackPercent);
            hangarShipDpsBuffMult *= hangarPassiveMult;
            hangarFighterDpsBuffMult *= hangarPassiveMult;
            passiveRepairMult = HullArchetypePassiveEffects.GetPlannedMultiplier(upgradeArchetype, plannedFleetArchetypes, HullArchetypePassiveEffects.k_healthRegenPercent);
            passiveShieldGaugeMult = HullArchetypePassiveEffects.GetPlannedMultiplier(upgradeArchetype, plannedFleetArchetypes, HullArchetypePassiveEffects.k_shieldGaugePercent);
            passiveShieldRegenMult = HullArchetypePassiveEffects.GetPlannedMultiplier(upgradeArchetype, plannedFleetArchetypes, HullArchetypePassiveEffects.k_shieldRegenPercent);
        }

        if (includeBodyStats == true)
        {
            float baseHealth = stats.health * healthMultiplier;
            float iapHealthBonus = GetIapHullHealthBonus(upgradeArchetype);
            entries.Add(MakeNumericStatWithFlatBonus(loc.Get("UIFleet_Stats_Health"), baseHealth, iapHealthBonus, healthBuffMult));
            entries.Add(MakeNumericStat(loc.Get("UIFleet_Stats_TurnRate"), stats.turnRate));
            entries.Add(MakeNumericStat(loc.Get("UIFleet_Stats_Repair"), stats.repair * healthMultiplier, passiveRepairMult));
        }

        if (HasInstalledSlot(stats.beamModuleSubType) == true)
        {
            float beamAttackSum = Sum(stats.beamAttacks) * attackMultiplier;
            entries.Add(MakeNumericStat(loc.Get("UIFleet_Stats_BeamDps"), beamAttackSum, beamDpsBuffMult));
        }

        if (HasInstalledSlot(stats.missileModuleSubType) == true)
        {
            float missileAttackSum = Sum(stats.missileAttacks) * attackMultiplier;
            entries.Add(MakeNumericStat(loc.Get("UIFleet_Stats_MissileDps"), missileAttackSum, missileDpsBuffMult));
            entries.Add(MakeMinMaxValueOnly(loc.Get("UIFleet_Stats_MissileSilenceTime"), stats.missileSilenceTimes, stats.missileModuleSubType, "F1", "s"));
        }

        if (HasInstalledSlot(stats.hangarModuleSubType) == true)
        {
            entries.Add(MakeNumericStat(loc.Get("UIFleet_Stats_FighterAttackPowerToShip"), Sum(stats.hangarShipAttacks) * attackMultiplier, hangarShipDpsBuffMult));
            entries.Add(MakeNumericStat(loc.Get("UIFleet_Stats_FighterAttackPowerToFighter"), Sum(stats.hangarFighterAttacks) * attackMultiplier, hangarFighterDpsBuffMult));
            entries.Add(MakeMinMaxValueOnly(loc.Get("UIFleet_Stats_FighterAmmo"), stats.hangarAmmos, stats.hangarModuleSubType, "F0", ""));
            entries.Add(MakeMinMaxValueOnly(loc.Get("UIFleet_Stats_FighterHealth"), ScaleArray(stats.hangarHealths, healthMultiplier), stats.hangarModuleSubType, "F0", ""));
            entries.Add(MakeMinMaxValueOnly(loc.Get("UIFleet_Stats_FighterDisrupt"), stats.hangarAirDisrupts, stats.hangarModuleSubType, "F3", "s"));
        }

        if (stats.shieldInstalled == true)
        {
            entries.Add(MakeNumericStat(loc.Get("UIFleet_Stats_ShieldGauge"), stats.shieldGauge, passiveShieldGaugeMult));
            entries.Add(MakeNumericStat(loc.Get("UIFleet_Stats_ShieldRegenRate"), stats.shieldRegenRate, passiveShieldRegenMult));
        }

        // 요격체는 모듈 1개만 장착 가능(추가 배치 없음) — 슬롯 종합 없이 그대로 표시
        for (int i = 0; i < stats.interceptorRegenTimes.Length; i++)
        {
            if (string.IsNullOrEmpty(stats.interceptorModuleSubType[i]) == true) continue;
            entries.Add(MakeNumericStat(loc.Get("UIFleet_Stats_InterceptorCount"), stats.interceptorCounts[i]));
            entries.Add(MakeNumericStat(loc.Get("UIFleet_Stats_InterceptorRegenTime"), stats.interceptorRegenTimes[i]));
        }

        return entries;
    }

    // entry를 baselineByLabel(라벨→기준 스탯)과 비교해 리치텍스트 diff 반환, 변화 없거나 비교 불가면 null.
    // 화면엔 소수 1자리로 버림된 값이 보이므로(UIStatRow.SetStatRow), diff도 원본 float가 아니라 버림된 값 기준으로
    // 계산해야 표시값과 어긋나지 않음(예: 3.3→6.7이면 +3.4가 나와야지 원본 float 차이인 +3.3이 나오면 안 됨)
    public static string BuildDiffText(ShipStatRowEntry entry, Dictionary<string, ShipStatRowEntry> baselineByLabel)
    {
        if (entry.hasCompareValue == false) return null;
        if (baselineByLabel == null) return null;

        float baselineValue = 0f;
        if (baselineByLabel.TryGetValue(entry.label, out ShipStatRowEntry baselineEntry) == true)
        {
            if (baselineEntry.hasCompareValue == false) return null;
            baselineValue = baselineEntry.compareValue;
        }

        float entryFloored = CommonUtility.FloorToDecimals(entry.compareValue, 1);
        float baselineFloored = CommonUtility.FloorToDecimals(baselineValue, 1);
        float diff = entryFloored - baselineFloored;
        if (diff == 0f) return null;

        string sign = diff > 0f ? "+" : "";
        string color = diff > 0f ? "red" : "blue";
        return $"<color={color}>({sign}{diff:F1})</color>";
    }

    // multiplier가 1이면 원본 배열을 그대로 재사용해 불필요한 GC Alloc 방지
    private static float[] ScaleArray(float[] values, float multiplier)
    {
        if (multiplier == 1f) return values;
        float[] result = new float[values.Length];
        for (int i = 0; i < values.Length; i++)
            result[i] = values[i] * multiplier;
        return result;
    }

    private static float Sum(float[] values)
    {
        float total = 0f;
        for (int i = 0; i < values.Length; i++)
            total += values[i];
        return total;
    }

    // 함체 속도 행 — Build 기본 목록에는 없고 로드아웃 화면의 함체 행 성능에서만 추가로 표시
    public static ShipStatRowEntry MakeHullSpeedEntry(float speed)
    {
        return MakeNumericStat(LocalizationManager.Instance.Get("UIFleet_Stats_Speed"), speed);
    }

    // buffMultiplier: 보상카드 지속버프 배율(기본 1=버프 없음) — value에 곱해 최종값을 만들고, 늘어난 만큼은 buffDiffText로 별도 표시
    // 영구 상품 perm_hull_health 체력 가산 — 내 함선 열람(upgradeArchetype 지정)일 때만 표시값에 반영(실제 적용은 ModuleHull, 탐사 전투만)
    private static float GetIapHullHealthBonus(string upgradeArchetype)
    {
        if (string.IsNullOrEmpty(upgradeArchetype) == true) return 0f;
        Commander commander = DataManager.Instance.m_currentCommander;
        if (commander == null || commander.HasPermanentProduct(IAPManager.PRODUCT_PERM_HULL_HEALTH) == false) return 0f;
        return IAPManager.k_permHullHealthBonus;
    }

    // 최종값 = (원본 + 고정 가산) × 배율 — ModuleHull 최대체력과 같은 순서, 원본 대비 증가분을 녹색 diff로 표시
    private static ShipStatRowEntry MakeNumericStatWithFlatBonus(string label, float value, float flatBonus, float buffMultiplier)
    {
        float valueWithBonus = value + flatBonus;
        float finalValue = valueWithBonus * buffMultiplier;
        bool hasBuff = flatBonus != 0f || buffMultiplier != 1f;
        string buffDiffText = hasBuff == true ? BuildBuffDiffText(finalValue, value) : null;
        return new ShipStatRowEntry { label = label, value = finalValue, isNumericValue = true, compareValue = finalValue, hasCompareValue = true, buffDiffText = buffDiffText };
    }

    private static ShipStatRowEntry MakeNumericStat(string label, float value, float buffMultiplier = 1f)
    {
        float finalValue = value * buffMultiplier;
        string buffDiffText = buffMultiplier != 1f ? BuildBuffDiffText(finalValue, value) : null;
        return new ShipStatRowEntry { label = label, value = finalValue, isNumericValue = true, compareValue = finalValue, hasCompareValue = true, buffDiffText = buffDiffText };
    }

    // 화면에 보이는 값(UIStatRow.SetStatRow, 버림 처리됨)과 같은 버림 규칙으로 diff를 계산해야
    // "원본값 + diff == 최종값"이 항상 성립함. 보상카드 지속버프는 항상 증가(양수)이므로 부호 없이 녹색 "(+n.n)"으로 고정 표기
    private static string BuildBuffDiffText(float finalValue, float baseValue)
    {
        float finalFloored = CommonUtility.FloorToDecimals(finalValue, 1);
        float baseFloored = CommonUtility.FloorToDecimals(baseValue, 1);
        float diff = finalFloored - baseFloored;
        return $"<color=#4CD97B>(+{diff:F1})</color>";
    }

    private static ShipStatRowEntry MakeValueOnly(string label, string valueText)
    {
        return new ShipStatRowEntry { label = label, rawValueText = valueText, isNumericValue = false };
    }

    private static bool HasInstalledSlot(string[] slotSubType)
    {
        for (int i = 0; i < slotSubType.Length; i++)
        {
            if (string.IsNullOrEmpty(slotSubType[i]) == false) return true;
        }
        return false;
    }

    // 슬롯이 여러 개인 비-DPS 스탯(탄약/체력/침묵시간 등)을 최소~최대 범위 텍스트로 압축. 슬롯이 1개거나 값이 동일하면 단일 숫자만 표시
    // values는 슬롯 인덱스와 1:1 — 미장착 슬롯(slotSubType이 빈 값)은 집계에서 제외
    private static ShipStatRowEntry MakeMinMaxValueOnly(string label, float[] values, string[] slotSubType, string numberFormat, string suffix)
    {
        float min = 0f;
        float max = 0f;
        bool hasValue = false;
        for (int i = 0; i < values.Length; i++)
        {
            if (string.IsNullOrEmpty(slotSubType[i]) == true) continue;
            if (hasValue == false)
            {
                min = values[i];
                max = values[i];
                hasValue = true;
                continue;
            }
            if (values[i] < min) min = values[i];
            if (values[i] > max) max = values[i];
        }

        string valueText = UnityEngine.Mathf.Approximately(min, max)
            ? $"{min.ToString(numberFormat)}{suffix}"
            : $"{min.ToString(numberFormat)}~{max.ToString(numberFormat)}{suffix}";

        return MakeValueOnly(label, valueText);
    }
}
