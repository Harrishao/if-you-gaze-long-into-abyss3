using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Absf;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using Il2CppInterop.Runtime.InteropTypes;
using Project;
using Project.AbilityEffect;
using Project.BattleSituations;
using Project.Ingame;
using Project.Ingame.AbilityScope;
using Project.Master;
using Project.Master.NoaMessagePack;
using Project.Nether;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Unity;

public static class AbyssCodeCatalogReader
{
    public const string JsonFileName = "abyss-codes-dump.json";
    public const string MarkdownFileName = "abyss-codes-dump.md";

    private static readonly Regex RichTextTagRegex = new("<[^>]+>", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static bool IsMasterReady(out bool abilityStoreReady)
    {
        abilityStoreReady = false;
        try
        {
            MasterDataStore? master = Engine.Get<MasterDataStore>();
            var codes = master?.GetCache<MNetherCodes>();
            if (codes == null || codes.Length == 0)
            {
                return false;
            }

            try
            {
                NetherCodeAbilityAssetDataStore? abilityStore = Engine.Get<NetherCodeAbilityAssetDataStore>();
                var dict = abilityStore?._abilities;
                abilityStoreReady = dict != null && dict.Count > 0;
            }
            catch
            {
                abilityStoreReady = false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static AbyssCodeCatalogSnapshot ReadCatalogSnapshot()
    {
        var snapshot = new AbyssCodeCatalogSnapshot
        {
            CapturedAtUtc = DateTimeOffset.UtcNow
        };

        try
        {
            MasterDataStore? master = Engine.Get<MasterDataStore>();
            if (master == null)
            {
                snapshot.Available = false;
                snapshot.Error = "MasterDataStore 尚未就绪。";
                return snapshot;
            }

            var rawCodes = master.GetCache<MNetherCodes>();
            if (rawCodes == null || rawCodes.Length == 0)
            {
                snapshot.Available = false;
                snapshot.Error = "MNetherCodes 主表为空或尚未加载。";
                return snapshot;
            }

            NetherCodeAbilityAssetDataStore? netherAbilityStore = TryGetEngine<NetherCodeAbilityAssetDataStore>();
            AbilityAssetDataStore? commonAbilityStore = TryGetEngine<AbilityAssetDataStore>();
            snapshot.AbilityStoreReady = netherAbilityStore?._abilities != null && netherAbilityStore._abilities.Count > 0;

            // 1) Read MNethers definitions.
            var netherModeById = new Dictionary<long, string>();
            var rawNethers = master.GetCache<MNethers>();
            if (rawNethers != null)
            {
                for (int i = 0; i < rawNethers.Length; i++)
                {
                    MNethers? row = rawNethers[i];
                    if (row == null)
                    {
                        continue;
                    }

                    string modeKey = ResolveModeKey(row.id, row.type);
                    netherModeById[row.id] = modeKey;
                    snapshot.Nethers.Add(new AbyssNetherDefinitionDto
                    {
                        Id = row.id,
                        Type = row.type,
                        ModeKey = modeKey,
                        Title = CleanText(row.title),
                        MaxCodeCount = row.nether_code_amount
                    });
                }
            }

            // 2) Group MNetherCodeLevelEffects by m_nether_code_id.
            var levelEffectsByCodeId = new Dictionary<long, List<AbyssCodeLevelEffectDto>>();
            var rawLevelEffects = master.GetCache<MNetherCodeLevelEffects>();
            if (rawLevelEffects != null)
            {
                for (int i = 0; i < rawLevelEffects.Length; i++)
                {
                    MNetherCodeLevelEffects? lv = rawLevelEffects[i];
                    if (lv == null)
                    {
                        continue;
                    }

                    if (!levelEffectsByCodeId.TryGetValue(lv.m_nether_code_id, out List<AbyssCodeLevelEffectDto>? list))
                    {
                        list = new List<AbyssCodeLevelEffectDto>();
                        levelEffectsByCodeId[lv.m_nether_code_id] = list;
                    }

                    list.Add(new AbyssCodeLevelEffectDto
                    {
                        Level = lv.level,
                        Name = CleanText(lv.name),
                        Description = CleanText(lv.description),
                        EffectType = lv.effect_type,
                        Param1 = lv.effect_parameter_1,
                        Param2 = lv.effect_parameter_2,
                        Param3 = lv.effect_parameter_3,
                        Power = lv.power
                    });
                }

                foreach (var kv in levelEffectsByCodeId)
                {
                    kv.Value.Sort((a, b) => a.Level.CompareTo(b.Level));
                }
            }

            // 3) Read MNetherCodes entries & structured ability data.
            int resolvedCount = 0;
            for (int i = 0; i < rawCodes.Length; i++)
            {
                MNetherCodes? row = rawCodes[i];
                if (row == null)
                {
                    continue;
                }

                string modeKey = netherModeById.TryGetValue(row.m_nether_id, out string? mappedMode)
                    ? mappedMode
                    : $"nether:{row.m_nether_id}";

                List<AbyssCodeLevelEffectDto> levelEffects = levelEffectsByCodeId.TryGetValue(row.id, out List<AbyssCodeLevelEffectDto>? foundLevels)
                    ? foundLevels
                    : new List<AbyssCodeLevelEffectDto>();

                int maxLevel = 0;
                for (int l = 0; l < levelEffects.Count; l++)
                {
                    if (levelEffects[l].Level > maxLevel)
                    {
                        maxLevel = levelEffects[l].Level;
                    }
                }
                if (maxLevel == 0)
                {
                    maxLevel = 1;
                }

                AbyssCodeAbilityDetailDto? ability = TryResolveCodeAbility(
                    row,
                    netherAbilityStore,
                    commonAbilityStore);
                if (ability != null)
                {
                    resolvedCount++;
                }

                snapshot.Codes.Add(new AbyssCodeEntryDto
                {
                    Id = row.id,
                    NetherId = row.m_nether_id,
                    ModeKey = modeKey,
                    Name = CleanText(row.name),
                    Description = CleanText(row.description),
                    CodeType = row.type,
                    CodeTypeName = ResolveCodeTypeName(row.type),
                    Rarity = row.rarity,
                    RarityLabel = ResolveRarityLabel(row.rarity),
                    Category = row.category,
                    CategoryLabel = ResolveCategoryLabel(row.category),
                    EffectType = row.effect_type,
                    EffectTypeName = ResolveEffectTypeName(row.effect_type),
                    Param1 = row.effect_parameter_1,
                    Param2 = row.effect_parameter_2,
                    Param3 = row.effect_parameter_3,
                    Power = row.power,
                    AssetId = row.asset_id ?? string.Empty,
                    MaxLevel = maxLevel,
                    RuntimeMaxLevel = SafeGetRuntimeMaxLevel(row.id),
                    LevelEffects = levelEffects,
                    Ability = ability
                });
            }

            snapshot.Codes.Sort((a, b) =>
            {
                int modeCmp = ModeOrder(a.ModeKey).CompareTo(ModeOrder(b.ModeKey));
                if (modeCmp != 0) return modeCmp;
                int modeStrCmp = string.Compare(a.ModeKey, b.ModeKey, StringComparison.OrdinalIgnoreCase);
                if (modeStrCmp != 0) return modeStrCmp;
                int catCmp = a.Category.CompareTo(b.Category);
                if (catCmp != 0) return catCmp;
                return a.Id.CompareTo(b.Id);
            });

            // 4) Read MNetherCodeCategorySkills entries.
            var rawCategorySkills = master.GetCache<MNetherCodeCategorySkills>();
            if (rawCategorySkills != null)
            {
                for (int i = 0; i < rawCategorySkills.Length; i++)
                {
                    MNetherCodeCategorySkills? skill = rawCategorySkills[i];
                    if (skill == null)
                    {
                        continue;
                    }

                    string modeKey = netherModeById.TryGetValue(skill.m_nether_id, out string? mappedMode)
                        ? mappedMode
                        : $"nether:{skill.m_nether_id}";

                    AbyssCodeAbilityDetailDto? ability = TryResolveCategorySkillAbility(
                        skill,
                        netherAbilityStore,
                        commonAbilityStore);

                    snapshot.CategorySkills.Add(new AbyssCodeCategorySkillDto
                    {
                        Id = skill.id,
                        NetherId = skill.m_nether_id,
                        ModeKey = modeKey,
                        Category = skill.category,
                        CategoryLabel = ResolveCategoryLabel(skill.category),
                        Counter = skill.counter,
                        Name = CleanText(skill.name),
                        Description = CleanText(skill.description),
                        EffectType = skill.effect_type,
                        EffectTypeName = ResolveEffectTypeName(skill.effect_type),
                        Param1 = skill.effect_parameter_1,
                        Param2 = skill.effect_parameter_2,
                        Param3 = skill.effect_parameter_3,
                        Ability = ability
                    });
                }

                snapshot.CategorySkills.Sort((a, b) =>
                {
                    int modeCmp = ModeOrder(a.ModeKey).CompareTo(ModeOrder(b.ModeKey));
                    if (modeCmp != 0) return modeCmp;
                    int catCmp = a.Category.CompareTo(b.Category);
                    if (catCmp != 0) return catCmp;
                    int cntCmp = a.Counter.CompareTo(b.Counter);
                    if (cntCmp != 0) return cntCmp;
                    return a.Id.CompareTo(b.Id);
                });
            }

            snapshot.TotalCodes = snapshot.Codes.Count;
            snapshot.AbilityResolvedCount = resolvedCount;
            snapshot.Available = true;
            return snapshot;
        }
        catch (Exception ex)
        {
            snapshot.Available = false;
            snapshot.Error = $"读取深渊代码主表失败：{ex.Message}";
            return snapshot;
        }
    }

    public static void ExportToFiles(AbyssCodeCatalogSnapshot snapshot, string dataDir)
    {
        if (snapshot == null || string.IsNullOrWhiteSpace(dataDir))
        {
            return;
        }

        Directory.CreateDirectory(dataDir);

        string jsonPath = Path.Combine(dataDir, JsonFileName);
        string mdPath = Path.Combine(dataDir, MarkdownFileName);

        snapshot.ExportedJsonPath = jsonPath;
        snapshot.ExportedMarkdownPath = mdPath;

        string json = JsonSerializer.Serialize(snapshot, ExportJsonOptions);
        WriteAtomic(jsonPath, json);

        string markdown = AbyssCodeCatalogFormatter.FormatMarkdown(snapshot);
        WriteAtomic(mdPath, markdown);
    }

    // Keep version-sensitive model access behind the caller's catch. A missing
    // interop getter can fail during JIT compilation, before this method runs.
    private static AbyssCodeAbilityDetailDto? ReadModelAbility(long codeId)
    {
        var effects = NetherCodeModel.CreateModel(codeId, 1)?.Effects;
        // IL2CPP exposes Count on IReadOnlyCollection, separate from the indexer.
        var collection = effects?.TryCast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<NetherCodeEffectEntryModel>>();
        if (effects == null || collection == null)
        {
            return null;
        }

        // The catalog currently represents one ability per code. Non-ability
        // effects can precede the first usable ability in a group.
        int count = collection.Count;
        for (int i = 0; i < count; i++)
        {
            var entry = effects[i];
            var ability = entry?.AbilityEffect;
            if (entry != null && ability?.Effect is { } effect)
            {
                return ExtractAbilityDetail(effect, ability.Level, "NetherCodeModel", entry.Parameter1);
            }
        }

        return null;
    }

    private static AbyssCodeAbilityDetailDto? TryResolveCodeAbility(
        MNetherCodes row,
        NetherCodeAbilityAssetDataStore? netherAbilityStore,
        AbilityAssetDataStore? commonAbilityStore)
    {
        try
        {
            IAbilityEffectData? effectData = null;
            int abilityLevel = 1;
            string source = string.Empty;

            try
            {
                var detail = ReadModelAbility(row.id);
                if (detail != null)
                {
                    return detail;
                }
            }
            catch
            {
                // Fallback to direct asset stores below.
            }

            if (row.effect_parameter_1 > 0)
            {
                if (row.effect_type == (int)NetherCodeEffectType.NetherAbility && netherAbilityStore != null)
                {
                    try
                    {
                        effectData = netherAbilityStore.GetAbilityEffectAsset(row.effect_parameter_1);
                        if (effectData != null)
                        {
                            abilityLevel = row.effect_parameter_2 > 0 ? (int)Math.Min(int.MaxValue, row.effect_parameter_2) : 1;
                            source = "NetherCodeAbilityStore";
                        }
                    }
                    catch
                    {
                        // Leave null.
                    }
                }
                else if (row.effect_type == (int)NetherCodeEffectType.CommonAbility && commonAbilityStore != null)
                {
                    try
                    {
                        effectData = commonAbilityStore.GetAbilityEffectAsset(row.effect_parameter_1);
                        if (effectData != null)
                        {
                            abilityLevel = row.effect_parameter_2 > 0 ? (int)Math.Min(int.MaxValue, row.effect_parameter_2) : 1;
                            source = "CommonAbilityStore";
                        }
                    }
                    catch
                    {
                        // Leave null.
                    }
                }
            }

            if (effectData == null)
            {
                return null;
            }

            return ExtractAbilityDetail(effectData, abilityLevel, source, row.effect_parameter_1);
        }
        catch
        {
            return null;
        }
    }

    private static AbyssCodeAbilityDetailDto? TryResolveCategorySkillAbility(
        MNetherCodeCategorySkills skill,
        NetherCodeAbilityAssetDataStore? netherAbilityStore,
        AbilityAssetDataStore? commonAbilityStore)
    {
        try
        {
            IAbilityEffectData? effectData = null;
            int abilityLevel = 1;
            string source = string.Empty;

            try
            {
                NetherCodeAbilityEffectModel? model = NetherCodeAbilityEffectModel.CreateModel(skill);
                if (model?.Effect != null)
                {
                    effectData = model.Effect;
                    abilityLevel = Math.Max(1, model.Level);
                    source = "NetherCodeAbilityEffectModel";
                }
            }
            catch
            {
                // Fallback below.
            }

            if (effectData == null && skill.effect_parameter_1 > 0)
            {
                if (skill.effect_type == (int)NetherCodeEffectType.NetherAbility && netherAbilityStore != null)
                {
                    try
                    {
                        effectData = netherAbilityStore.GetAbilityEffectAsset(skill.effect_parameter_1);
                        if (effectData != null)
                        {
                            abilityLevel = skill.effect_parameter_2 > 0 ? (int)Math.Min(int.MaxValue, skill.effect_parameter_2) : 1;
                            source = "NetherCodeAbilityStore";
                        }
                    }
                    catch
                    {
                        // Leave null.
                    }
                }
                else if (skill.effect_type == (int)NetherCodeEffectType.CommonAbility && commonAbilityStore != null)
                {
                    try
                    {
                        effectData = commonAbilityStore.GetAbilityEffectAsset(skill.effect_parameter_1);
                        if (effectData != null)
                        {
                            abilityLevel = skill.effect_parameter_2 > 0 ? (int)Math.Min(int.MaxValue, skill.effect_parameter_2) : 1;
                            source = "CommonAbilityStore";
                        }
                    }
                    catch
                    {
                        // Leave null.
                    }
                }
            }

            if (effectData == null)
            {
                return null;
            }

            return ExtractAbilityDetail(effectData, abilityLevel, source, skill.effect_parameter_1);
        }
        catch
        {
            return null;
        }
    }

    private static AbyssCodeAbilityDetailDto ExtractAbilityDetail(
        IAbilityEffectData effectData,
        int abilityLevel,
        string source,
        long fallbackAbilityId)
    {
        long abilityId = fallbackAbilityId;
        try
        {
            if (effectData.ID > 0)
            {
                abilityId = effectData.ID;
            }
        }
        catch
        {
            // Keep fallback ID.
        }

        var detail = new AbyssCodeAbilityDetailDto
        {
            AbilityEffectId = abilityId,
            AbilityLevel = Math.Max(1, abilityLevel),
            Source = source
        };

        // Scope
        try
        {
            AbilityScopeBase? scope = effectData.Scope;
            if (scope != null)
            {
                detail.ScopeType = GetIl2CppTypeName(scope);
                ExtractScope(scope, detail);
            }
        }
        catch
        {
            // Leave scope empty.
        }

        // Target
        try
        {
            var target = effectData.Target;
            if (target != null)
            {
                detail.TargetType = GetIl2CppTypeName(target);
            }
        }
        catch
        {
            // Leave target empty.
        }

        // Situations
        try
        {
            var situations = effectData.Situations;
            if (situations != null)
            {
                for (int i = 0; i < situations.Count; i++)
                {
                    BattleSituationBase? sit = situations[i];
                    if (sit == null)
                    {
                        continue;
                    }

                    detail.Situations.Add(ExtractSituation(sit));
                }
            }
        }
        catch
        {
            // Leave situations partial.
        }

        // AbilityEffect
        try
        {
            AbilityEffectBase? effect = effectData.GetAbilityEffect(Math.Max(1, abilityLevel), 0);
            if (effect != null)
            {
                detail.EffectClass = GetIl2CppTypeName(effect);
                ExtractAbilityEffect(effect, detail);
            }
        }
        catch (Exception ex)
        {
            detail.ExtraDetail = $"GetAbilityEffect 失败: {ex.Message}";
        }

        return detail;
    }

    private static void ExtractScope(AbilityScopeBase scope, AbyssCodeAbilityDetailDto detail)
    {
        AbilityScopePlayerSide? playerSide = scope.TryCast<AbilityScopePlayerSide>();
        if (playerSide != null)
        {
            detail.PlayerScope = BuildPlayerScope(playerSide);
            return;
        }

        AbilityScopeEnemySide? enemySide = scope.TryCast<AbilityScopeEnemySide>();
        if (enemySide != null)
        {
            detail.EnemyScope = BuildEnemyScope(enemySide);
            return;
        }

        AbilityScopeAllUnit? allUnit = scope.TryCast<AbilityScopeAllUnit>();
        if (allUnit != null)
        {
            if (allUnit._player != null && allUnit._player.Include)
            {
                detail.PlayerScope = allUnit._player.Setting != null
                    ? BuildPlayerScope(allUnit._player.Setting)
                    : new AbyssCodeScopeFilterDto { RawSummary = "All" };
            }

            if (allUnit._enemy != null && allUnit._enemy.Include)
            {
                detail.EnemyScope = allUnit._enemy.Setting != null
                    ? BuildEnemyScope(allUnit._enemy.Setting)
                    : new AbyssCodeScopeFilterDto { RawSummary = "All" };
            }
            return;
        }

        AbilityScopeSelf? self = scope.TryCast<AbilityScopeSelf>();
        if (self != null)
        {
            detail.PlayerScope = new AbyssCodeScopeFilterDto { RawSummary = "Self" };
        }
    }

    private static AbyssCodeScopeFilterDto BuildPlayerScope(AbilityScopePlayerSide s) => new()
    {
        IgnoreDeadUnit = s._ignoreDeadUnit,
        PartyPositions = ExpandFlags(s._partyPosition),
        Elements = ExpandFlags(s._elementType),
        ManaTypes = ExpandFlags(s._manaType),
        Unions = ExpandFlags(s._unionType),
        JobGroups = ExpandFlags(s._jobGroupFlag),
        JobSpecies = ExpandFlags(s._jobSpeciesFlag),
        Weapons = ExpandFlags(s._weaponTypeFlag)
    };

    private static AbyssCodeScopeFilterDto BuildEnemyScope(AbilityScopeEnemySide s) => new()
    {
        IgnoreDeadUnit = s._ignoreDeadUnit,
        PartyPositions = ExpandFlags(s._partyPosition),
        Elements = ExpandFlags(s._elementType),
        JobGroups = ExpandFlags(s._jobGroupFlag),
        JobSpecies = ExpandFlags(s._jobSpeciesFlag),
        Weapons = ExpandFlags(s._weaponTypeFlag)
    };

    private static AbyssCodeSituationDto ExtractSituation(BattleSituationBase sit)
    {
        string typeName = GetIl2CppTypeName(sit);
        var dto = new AbyssCodeSituationDto
        {
            TypeName = typeName
        };

        try
        {
            dto.ProbabilityPerMille = sit._probabilityPerMille;
        }
        catch
        {
            // Ignore.
        }

        BattleSituationAboveErosion? aboveErosion = sit.TryCast<BattleSituationAboveErosion>();
        if (aboveErosion != null)
        {
            dto.Percent = aboveErosion.Percent;
            return dto;
        }

        BattleSituationBelowErosion? belowErosion = sit.TryCast<BattleSituationBelowErosion>();
        if (belowErosion != null)
        {
            dto.Percent = belowErosion.Percent;
            return dto;
        }

        BattleSituationDuration? duration = sit.TryCast<BattleSituationDuration>();
        if (duration != null)
        {
            dto.DurationMs = duration.MilliSec;
            return dto;
        }

        BattleSituationBelowHp? belowHp = sit.TryCast<BattleSituationBelowHp>();
        if (belowHp != null)
        {
            dto.Threshold = belowHp.HpThreshold;
            return dto;
        }

        BattleSituationExceedHp? exceedHp = sit.TryCast<BattleSituationExceedHp>();
        if (exceedHp != null)
        {
            dto.Threshold = exceedHp.HpThreshold;
            return dto;
        }

        BattleSituationActionCount? actionCount = sit.TryCast<BattleSituationActionCount>();
        if (actionCount != null)
        {
            dto.Count = actionCount.Count;
            dto.Summary = $"ActionCount(cnt={actionCount.Count}, skill={actionCount.SkillTypeFlag})";
            return dto;
        }

        BattleSituationReceiveBuff? receiveBuff = sit.TryCast<BattleSituationReceiveBuff>();
        if (receiveBuff != null)
        {
            dto.SpecifyBuffType = receiveBuff._specifyBuffType;
            if (receiveBuff._specifyBuffType)
            {
                BuffType bt = receiveBuff._buffType;
                dto.BuffTypeValue = (int)bt;
                dto.BuffTypeName = FormatBuffTypeName(bt);
            }
            dto.StackCount = receiveBuff._stackCount;
            return dto;
        }

        BattleSituationSpendBuff? spendBuff = sit.TryCast<BattleSituationSpendBuff>();
        if (spendBuff != null)
        {
            dto.SpecifyBuffType = spendBuff._specifyBuffType;
            if (spendBuff._specifyBuffType)
            {
                BuffType bt = spendBuff._buffType;
                dto.BuffTypeValue = (int)bt;
                dto.BuffTypeName = FormatBuffTypeName(bt);
            }
            return dto;
        }

        BattleSituationActivateForceChainAssignedOnlyOnStart? fcAssigned = sit.TryCast<BattleSituationActivateForceChainAssignedOnlyOnStart>();
        if (fcAssigned != null)
        {
            dto.SpecifyBuffType = fcAssigned._specifyBuffType;
            if (fcAssigned._specifyBuffType)
            {
                BuffType bt = fcAssigned._buffType;
                dto.BuffTypeValue = (int)bt;
                dto.BuffTypeName = FormatBuffTypeName(bt);
            }
            dto.StackCount = fcAssigned._stackCount;
            return dto;
        }

        return dto;
    }

    private static void ExtractAbilityEffect(AbilityEffectBase effect, AbyssCodeAbilityDetailDto detail)
    {
        // Try collecting tags if effect implements IAbilityEffectTags.
        TryExtractEffectTags(effect, detail);

        AbilityEffectParameterBuff? paramBuff = effect.TryCast<AbilityEffectParameterBuff>();
        if (paramBuff != null)
        {
            ExtractBuffList(paramBuff.Buffs, detail.Buffs);
            PopulateCrestGrantCount(detail);
            return;
        }

        AbilityEffectPassiveBuff? passiveBuff = effect.TryCast<AbilityEffectPassiveBuff>();
        if (passiveBuff != null)
        {
            ExtractBuffList(passiveBuff.Buffs, detail.Buffs);
            PopulateCrestGrantCount(detail);
            return;
        }

        AbilityEffectErosionLinkedBuff? erosionLinked = effect.TryCast<AbilityEffectErosionLinkedBuff>();
        if (erosionLinked != null)
        {
            string range = $"{erosionLinked.Min?.PerMille ?? 0}‰->{erosionLinked.Max?.PerMille ?? 0}‰";
            if (erosionLinked.Min?.Effect != null)
            {
                AbyssCodeBuffParamDto? minDto = BuildBuffParam(erosionLinked.Min.Effect, $"min@{erosionLinked.Min.PerMille}‰ ({range})");
                if (minDto != null) detail.Buffs.Add(minDto);
            }
            if (erosionLinked.Max?.Effect != null)
            {
                AbyssCodeBuffParamDto? maxDto = BuildBuffParam(erosionLinked.Max.Effect, $"max@{erosionLinked.Max.PerMille}‰ ({range})");
                if (maxDto != null) detail.Buffs.Add(maxDto);
            }
            detail.ExtraDetail = $"erosionRange={range}";
            return;
        }

        AbilityEffectHpLinkedBuff? hpLinked = effect.TryCast<AbilityEffectHpLinkedBuff>();
        if (hpLinked != null)
        {
            string range = $"{hpLinked.Min?.PerMille ?? 0}‰->{hpLinked.Max?.PerMille ?? 0}‰";
            if (hpLinked.Min?.Effect != null)
            {
                AbyssCodeBuffParamDto? minDto = BuildBuffParam(hpLinked.Min.Effect, $"min@{hpLinked.Min.PerMille}‰ ({range})");
                if (minDto != null) detail.Buffs.Add(minDto);
            }
            if (hpLinked.Max?.Effect != null)
            {
                AbyssCodeBuffParamDto? maxDto = BuildBuffParam(hpLinked.Max.Effect, $"max@{hpLinked.Max.PerMille}‰ ({range})");
                if (maxDto != null) detail.Buffs.Add(maxDto);
            }
            detail.ExtraDetail = $"hpRange={range}";
            return;
        }

        AbilityEffectStackLinkedBuff? stackLinked = effect.TryCast<AbilityEffectStackLinkedBuff>();
        if (stackLinked != null)
        {
            BuffType linked = stackLinked.LinkedBuffType;
            detail.LinkedBuffTypeValue = (int)linked;
            detail.LinkedBuffTypeName = FormatBuffTypeName(linked);
            detail.ExtraDetail = $"linkedBuff={linked}";
            ExtractBuffList(stackLinked.Buffs, detail.Buffs);
            return;
        }

        AbilityEffectStackSumLinkedBuff? stackSumLinked = effect.TryCast<AbilityEffectStackSumLinkedBuff>();
        if (stackSumLinked != null)
        {
            BuffType linked = stackSumLinked.LinkedBuffType;
            detail.LinkedBuffTypeValue = (int)linked;
            detail.LinkedBuffTypeName = FormatBuffTypeName(linked);
            detail.ExtraDetail = $"linkedBuff={linked}, ref={stackSumLinked.StackSumReferenceTarget}, step={stackSumLinked.StacksPerStep}";
            ExtractBuffList(stackSumLinked.Buffs, detail.Buffs);
            return;
        }

        AbilityEffectPartyMemberCountLinkedBuff? partyLinked = effect.TryCast<AbilityEffectPartyMemberCountLinkedBuff>();
        if (partyLinked != null)
        {
            var condNames = new List<string>();
            var conditions = partyLinked.Conditions;
            if (conditions != null)
            {
                for (int i = 0; i < conditions.Count; i++)
                {
                    IPartyMemberBuiltinCondition? cond = conditions[i];
                    if (cond != null)
                    {
                        string name = GetIl2CppTypeName(cond);
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            condNames.Add(name);
                        }
                    }
                }
            }

            string maxText = partyLinked.HasMaxCount ? partyLinked.MaxCount.ToString() : "unbounded";
            detail.ExtraDetail = $"includeSelf={partyLinked.IncludeSelf}, max={maxText}, conds=[{string.Join(",", condNames)}]";
            ExtractBuffList(partyLinked.PerUnitBuffs, detail.Buffs);
            return;
        }

        AbilityEffectAbnormalApply? abnormal = effect.TryCast<AbilityEffectAbnormalApply>();
        if (abnormal != null)
        {
            int? prob = abnormal.ApplyProbability != null ? abnormal.ApplyProbability.Value : null;
            detail.ExtraDetail = $"abnormal={abnormal.AbnormalType}, prob={prob?.ToString() ?? "?"}‰, dur={abnormal.Duration:0.##}s";
            return;
        }

        AbilityEffectChargeMana? chargeMana = effect.TryCast<AbilityEffectChargeMana>();
        if (chargeMana != null)
        {
            detail.ManaEnergy = chargeMana.Energy;
            detail.ExtraDetail = $"energy={chargeMana.Energy:0.##}";
            return;
        }

        AbilityEffectSkillCharge? skillCharge = effect.TryCast<AbilityEffectSkillCharge>();
        if (skillCharge != null)
        {
            detail.SkillChargePermille = skillCharge.ChargePermille;
            detail.ExtraDetail = $"charge={skillCharge.ChargePermille}‰";
            return;
        }

        AbilityEffectRecoverHp? recoverHp = effect.TryCast<AbilityEffectRecoverHp>();
        if (recoverHp != null)
        {
            detail.ExtraDetail = $"healType={recoverHp.HealType}, rate={recoverHp.RatePerMille}‰, fixed={recoverHp.FixedValue}, max={recoverHp.MaxHeal}";
            return;
        }

        AbilityEffectPerStackParameter? perStack = effect.TryCast<AbilityEffectPerStackParameter>();
        if (perStack != null)
        {
            detail.ExtraDetail = $"buff={perStack.SpecifyBuffType}, val={perStack.EffectValuePermille}‰";
            return;
        }

        AbilityEffectCrestRequirementReduction? crestRed = effect.TryCast<AbilityEffectCrestRequirementReduction>();
        if (crestRed != null)
        {
            detail.ExtraDetail = $"crest={crestRed.TargetCrestBuffType}, reduce={crestRed.ReductionAmount}, includeSelf={crestRed.IncludeSelf}";
        }
    }

    private static void TryExtractEffectTags(AbilityEffectBase effect, AbyssCodeAbilityDetailDto detail)
    {
        try
        {
            IAbilityEffectTags? tagged = effect.TryCast<IAbilityEffectTags>();
            if (tagged == null)
            {
                return;
            }

            var tags = tagged.GetEffectTags();
            if (tags == null)
            {
                return;
            }

            for (int i = 0; i < tags.Count; i++)
            {
                string? tag = tags[i];
                if (!string.IsNullOrWhiteSpace(tag))
                {
                    detail.EffectTags.Add(tag);
                }
            }
        }
        catch
        {
            // Optional tag extraction.
        }
    }

    private static void ExtractBuffList(
        Il2CppSystem.Collections.Generic.List<BuffParameterByType>? source,
        List<AbyssCodeBuffParamDto> target)
    {
        if (source == null)
        {
            return;
        }

        for (int i = 0; i < source.Count; i++)
        {
            AbyssCodeBuffParamDto? dto = BuildBuffParam(source[i], null);
            if (dto != null)
            {
                target.Add(dto);
            }
        }
    }

    private static AbyssCodeBuffParamDto? BuildBuffParam(BuffParameterByType? buff, string? rangeSummary)
    {
        if (buff == null)
        {
            return null;
        }

        BuffType bt = buff.buffType;
        var dto = new AbyssCodeBuffParamDto
        {
            BuffTypeValue = (int)bt,
            BuffTypeName = Enum.IsDefined(typeof(BuffType), bt) ? bt.ToString() : string.Empty,
            RangeSummary = rangeSummary
        };

        try
        {
            if (buff.TryGetRateParameter(bt, out ValuePermille? rate) && rate != null)
            {
                dto.RatePerMille = rate.Value;
            }
        }
        catch
        {
            // Ignore missing parameter type.
        }

        try
        {
            if (buff.TryGetFixedPermilleParameter(bt, out ValuePermille? fixPerm) && fixPerm != null)
            {
                dto.FixedPermille = fixPerm.Value;
            }
        }
        catch
        {
            // Ignore.
        }

        try
        {
            if (buff.TryGetFixedParameter(bt, out int fixVal))
            {
                dto.FixedValue = fixVal;
            }
        }
        catch
        {
            // Ignore.
        }

        try
        {
            if (buff.TryGetAbnormalParameter(bt, out ValuePermille? abn) && abn != null)
            {
                dto.AbnormalPermille = abn.Value;
            }
        }
        catch
        {
            // Ignore.
        }

        try
        {
            CrestBuffParameterReferenceBase? crestRef = buff.parameterReference?.TryCast<CrestBuffParameterReferenceBase>();
            if (crestRef != null)
            {
                dto.GrantStackCount = crestRef.grantStackCount;
            }
        }
        catch
        {
            // Ignore non-crest parameter reference.
        }

        try
        {
            BuffTargetFilter? filter = buff.BuffTargetFilter;
            if (filter != null)
            {
                dto.TargetFilterSummary = SummarizeTargetFilter(filter);
            }
        }
        catch
        {
            // Ignore.
        }

        return dto;
    }

    private static void PopulateCrestGrantCount(AbyssCodeAbilityDetailDto detail)
    {
        for (int i = 0; i < detail.Buffs.Count; i++)
        {
            AbyssCodeBuffParamDto b = detail.Buffs[i];
            if (b.GrantStackCount.HasValue &&
                (b.BuffTypeValue == (int)BuffType.CrestPassion || b.BuffTypeValue == (int)BuffType.CrestImpact))
            {
                detail.CrestGrantCount = b.GrantStackCount.Value;
                return;
            }
        }
    }

    private static int? SafeGetRuntimeMaxLevel(long codeId)
    {
        try
        {
            int lv = NetherUtility.GetNetherCodeMaxLevel(codeId);
            return lv > 0 ? lv : null;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatBuffTypeName(BuffType bt) =>
        Enum.IsDefined(typeof(BuffType), bt) ? bt.ToString() : string.Empty;

    private static string? SummarizeTargetFilter(BuffTargetFilter filter)
    {
        var parts = new List<string>();
        AddFilterPart(parts, "Pos", ExpandFlags(filter._partyPositionFlag));
        AddFilterPart(parts, "Elem", ExpandFlags(filter._elementTypeFlag));
        AddFilterPart(parts, "Weak", ExpandFlags(filter._elementWeakTypeFlag));
        AddFilterPart(parts, "Union", ExpandFlags(filter._unionTypeFlag));
        AddFilterPart(parts, "Job", ExpandFlags(filter._jobGroupFlag));
        AddFilterPart(parts, "Species", ExpandFlags(filter._jobSpeciesFlag));
        AddFilterPart(parts, "Weapon", ExpandFlags(filter._weaponTypeFlag));
        if (filter._ignoreDeadUnit) parts.Add("IgnoreDead");
        return parts.Count > 0 ? string.Join(",", parts) : null;
    }

    private static void AddFilterPart(List<string> parts, string label, List<string> values)
    {
        if (values.Count > 0)
        {
            parts.Add($"{label}={string.Join("/", values)}");
        }
    }

    private static List<string> ExpandFlags<TEnum>(TEnum value) where TEnum : struct, Enum
    {
        var list = new List<string>();
        long raw = Convert.ToInt64(value);
        if (raw == 0)
        {
            return list;
        }

        Array allValues = Enum.GetValues(typeof(TEnum));
        for (int i = 0; i < allValues.Length; i++)
        {
            object? item = allValues.GetValue(i);
            if (item == null)
            {
                continue;
            }

            long flag = Convert.ToInt64(item);
            if (flag == 0)
            {
                continue;
            }

            // Skip composite flags (only emit single-bit values).
            if ((flag & (flag - 1)) != 0)
            {
                continue;
            }

            if ((raw & flag) == flag)
            {
                list.Add(item.ToString() ?? flag.ToString());
            }
        }

        if (list.Count == 0)
        {
            list.Add(raw.ToString());
        }

        return list;
    }

    private static T? TryGetEngine<T>() where T : Il2CppObjectBase
    {
        try
        {
            return Engine.Get<T>();
        }
        catch
        {
            return null;
        }
    }

    private static string GetIl2CppTypeName(Il2CppObjectBase? obj)
    {
        if (obj == null)
        {
            return string.Empty;
        }

        try
        {
            Il2CppSystem.Object? il2cppObj = obj.TryCast<Il2CppSystem.Object>();
            var il2cppType = il2cppObj?.GetIl2CppType();
            return il2cppType?.Name ?? il2cppType?.FullName ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ResolveModeKey(long id, int type) => type switch
    {
        1 => "nether1",
        2 => "nether2",
        _ => $"nether:{id}"
    };

    private static int ModeOrder(string? modeKey)
    {
        if (string.Equals(modeKey, "nether1", StringComparison.OrdinalIgnoreCase)) return 0;
        if (string.Equals(modeKey, "nether2", StringComparison.OrdinalIgnoreCase)) return 1;
        return 2;
    }

    private static string ResolveCategoryLabel(int category) => category switch
    {
        (int)NetherCodeCategoryType.Technique => "红/Technique",
        (int)NetherCodeCategoryType.Strength => "黄/Strength",
        (int)NetherCodeCategoryType.ErosionResistance => "蓝/ErosionResistance",
        (int)NetherCodeCategoryType.ErosionEnhancement => "紫/ErosionEnhancement",
        _ => $"Category({category})"
    };

    private static string ResolveEffectTypeName(int raw) =>
        Enum.IsDefined(typeof(NetherCodeEffectType), raw)
            ? ((NetherCodeEffectType)raw).ToString()
            : string.Empty;

    private static string ResolveCodeTypeName(int raw) =>
        Enum.IsDefined(typeof(NetherCodeType), raw)
            ? ((NetherCodeType)raw).ToString()
            : $"Type({raw})";

    private static string ResolveRarityLabel(int rarity) => rarity switch
    {
        1 => "R",
        2 => "SR",
        3 => "SSR",
        4 => "LE",
        5 => "UQ",
        _ => $"R{rarity}"
    };

    private static string CleanText(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        string cleaned = RichTextTagRegex.Replace(input, string.Empty);
        return cleaned.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static void WriteAtomic(string path, string content)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }
}
