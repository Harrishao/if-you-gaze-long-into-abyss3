using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.AbyssNav.Unity;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using IfYouGazeLongIntoAbyss3.Diagnostics;
using IfYouGazeLongIntoAbyss3.EventClearing.Core;
using IfYouGazeLongIntoAbyss3.EventClearing.Unity;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Loot.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using IfYouGazeLongIntoAbyss3.Reappraisal.Core;
using IfYouGazeLongIntoAbyss3.Reappraisal.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Unity;
using IfYouGazeLongIntoAbyss3.WebApi.Core;

namespace IfYouGazeLongIntoAbyss3.WebApi.Unity;

public sealed class PluginApiBackend : IApiBackend
{
    public WashStatus GetWashStatus() => WashHost.Status();
    public WashStatus StartWash(WashPlan plan, out string? error) => WashHost.Snapshot(plan, out error);
    public WashStatus StopWash()
    {
        WashHost.Stop();
        return WashHost.Status();
    }

    public EventPreloadProbeResponse GetEventPreloadProbe(bool includeAllEvents) =>
        EventPreloadProbe.CaptureSnapshot(includeAllEvents);

    public HealthResponse GetHealth() => new()
    {
        Ok = true,
        PluginName = MyPluginInfo.PLUGIN_NAME,
        Version = MyPluginInfo.PLUGIN_VERSION,
        ApiVersion = 1,
        ServerTimeUtc = DateTimeOffset.UtcNow
    };

    public PluginStatusResponse GetStatus()
    {
        LootStatsDocument stats = LootRuntimeHost.GetStatsSnapshot();
        IReadOnlyList<LootCaptureRecord> recent = LootRuntimeHost.GetRecentCaptures();

        return new PluginStatusResponse
        {
            ActiveScene = AbyssSlRuntimeHost.SafeActiveSceneName(),
            AbyssSl = BuildAbyssSlStatus(),
            GeneralSl = BuildGeneralSlStatus(),
            AbyssNav = AbyssNavRuntimeHost.GetStatusSnapshot(),
            Loot = new LootStatusDto
            {
                CaptureEnabled = PluginConfig.EnableLootCapture.Value,
                StatsEnabled = PluginConfig.EnableLootStats.Value,
                RecentCount = recent.Count,
                MaxHistory = Math.Max(1, PluginConfig.MaxCaptureHistory.Value),
                Nether1Battles = stats.Buckets.Nether1.TotalBattles,
                Nether2Battles = stats.Buckets.Nether2.TotalBattles
            },
            Automation = Behaviour.GetAutomationStatusSnapshot(),
            EventClearing = EventClearingRuntimeHost.GetStatusSnapshot()
        };
    }

    public ResolvedItemDto ResolveItem(long contentId, int? contentType)
    {
        ResolvedItemMetadata meta = LootRuntimeHost.ResolveItemMetadataWithProbe(contentId, contentType, out int ct);

        bool isLens = LootItemClassifier.IsAppraisalLens(ct, contentId);
        bool isBag = !isLens && LootItemClassifier.IsEquipmentBag(ct, contentId, meta.IsEquipmentBagFromMaster);
        LootEquipmentType? equipType = LootItemClassifier.ResolveEquipmentType(isBag, contentId, meta.EquipmentTypeFromMaster);
        LootRarity rarity = LootItemClassifier.ResolveEffectiveRarity(ct, contentId, 0, meta.Rarity, isBag);
        int? bagRank = LootItemClassifier.InferBagRank(isBag, contentId);
        string name = !string.IsNullOrWhiteSpace(meta.Name)
            ? meta.Name
            : LootItemClassifier.BuildFallbackName(ct, contentId, rarity, isBag, equipType);

        return new ResolvedItemDto
        {
            ContentType = ct,
            ContentId = contentId,
            Name = name,
            Rarity = (int)rarity,
            RarityLabel = LootItemClassifier.FormatRarityLabel((int)rarity),
            IsEquipmentBag = isBag,
            EquipmentType = equipType.HasValue ? (int)equipType.Value : null,
            BagRank = bagRank,
            IsAppraisalLens = isLens
        };
    }

    public AbyssSlStatusDto UpdateAbyssSlSettings(bool? enabled, bool? defeatProtectionEnabled)
    {
        if (enabled.HasValue)
        {
            PluginConfig.EnableAbyssSl.Value = enabled.Value;
            if (!enabled.Value)
            {
                AbyssSlRuntimeHost.Abort("通过 API 关闭深渊 SL");
            }
        }

        if (defeatProtectionEnabled.HasValue)
        {
            PluginConfig.EnableAbyssDefeatProtection.Value = defeatProtectionEnabled.Value;
        }

        return BuildAbyssSlStatus();
    }

    public AbyssSlStatusDto AbortAbyssSl()
    {
        AbyssSlRuntimeHost.Abort("通过 API 手动中止返回地图");
        return BuildAbyssSlStatus();
    }

    public GeneralSlStatusDto GetGeneralSlStatus() => BuildGeneralSlStatus();

    public GeneralSlStatusDto UpdateGeneralSlSettings(bool? enabled)
    {
        if (enabled.HasValue)
        {
            PluginConfig.EnableGeneralSl.Value = enabled.Value;
            if (!enabled.Value)
            {
                GeneralSlRuntimeHost.Abort("通过 API 关闭通用 SL");
            }
        }

        return BuildGeneralSlStatus();
    }

    public GeneralSlStatusDto AbortGeneralSl(string? reason)
    {
        GeneralSlRuntimeHost.Abort(string.IsNullOrWhiteSpace(reason) ? "通过 API 手动中止通用 SL" : reason.Trim());
        return BuildGeneralSlStatus();
    }

    public GeneralSlRulesDocument GetGeneralSlRulesDocument() => GeneralSlRuntimeHost.GetRulesDocument();

    public bool ReplaceGeneralSlRules(IReadOnlyList<GeneralSlRule> rules, out List<string> errors) =>
        GeneralSlRuntimeHost.ReplaceRules(rules, out errors);

    public bool AddGeneralSlRule(GeneralSlRule rule, out GeneralSlRule? created, out List<string> errors) =>
        GeneralSlRuntimeHost.AddRule(rule, out created, out errors);

    public bool UpdateGeneralSlRule(
        string ruleId,
        GeneralSlRule rule,
        out GeneralSlRule? saved,
        out List<string> errors,
        out bool notFound) =>
        GeneralSlRuntimeHost.UpdateRule(ruleId, rule, out saved, out errors, out notFound);

    public bool SetGeneralSlRuleEnabled(string ruleId, bool enabled, out GeneralSlRule? saved) =>
        GeneralSlRuntimeHost.SetRuleEnabled(ruleId, enabled, out saved);

    public bool DeleteGeneralSlRule(string ruleId) =>
        GeneralSlRuntimeHost.DeleteRule(ruleId);

    public bool CopyGeneralSlRule(string ruleId, string? newName, out GeneralSlRule? copied) =>
        GeneralSlRuntimeHost.CopyRule(ruleId, newName, out copied);

    public GeneralSlConditionDocument GetGeneralSlCondition() => GeneralSlRuntimeHost.GetConditionDocument();

    public bool SaveGeneralSlCondition(
        SlConditionNode? condition,
        out GeneralSlConditionDocument? saved,
        out List<string> errors) =>
        GeneralSlRuntimeHost.SaveCondition(condition, out saved, out errors);

    public GeneralSlConditionDocument ClearGeneralSlCondition() => GeneralSlRuntimeHost.ClearCondition();

    public GeneralSlEvaluationResult? EvaluateGeneralSlPreview(
        string? source,
        int? questType,
        long? questId,
        IReadOnlyList<LootDropEntry>? drops,
        SlConditionNode? overrideCondition,
        long? captureId,
        out string? error,
        out List<string>? validationErrors,
        IReadOnlyList<GeneralSlRule>? overrideRules = null)
    {
        error = null;
        validationErrors = null;

        LootCaptureRecord record;
        if (captureId.HasValue && captureId.Value > 0)
        {
            LootCaptureRecord? found = FindCaptureById(captureId.Value);
            if (found == null)
            {
                error = $"Capture #{captureId.Value} not found in recent history.";
                return null;
            }

            record = found;
        }
        else
        {
            int resolvedQuestType = questType ?? 5;
            int inferredStageType = resolvedQuestType is 4 or 102 ? 2 : 1;
            string resolvedSource = !string.IsNullOrWhiteSpace(source)
                ? source.Trim()
                : LootSourceClassifier.FromQuestType(resolvedQuestType, inferredStageType).ToString();

            record = new LootCaptureRecord
            {
                CaptureId = 0,
                Source = resolvedSource,
                QuestType = resolvedQuestType,
                QuestId = questId ?? 0,
                StageType = inferredStageType,
                Drops = drops != null ? new List<LootDropEntry>(drops) : new List<LootDropEntry>()
            };
        }

        if (overrideRules != null)
        {
            var normalized = new List<GeneralSlRule>(overrideRules.Count);
            var errs = new List<string>();
            for (int i = 0; i < overrideRules.Count; i++)
            {
                GeneralSlRule? raw = overrideRules[i];
                if (raw == null)
                {
                    continue;
                }

                GeneralSlRule rule = SlRuleValidator.NormalizeGeneralRule(raw, assignNewIdIfEmpty: true);
                List<string> ruleErrors = SlRuleValidator.ValidateGeneralRule(rule);
                for (int j = 0; j < ruleErrors.Count; j++)
                {
                    errs.Add($"rules[{i}] ({rule.Name}): {ruleErrors[j]}");
                }

                normalized.Add(rule);
            }

            if (errs.Count > 0)
            {
                validationErrors = errs;
                return null;
            }

            return GeneralSlRuleEvaluator.Evaluate(record, normalized);
        }

        if (overrideCondition != null)
        {
            SlConditionNode normalizedCondition = SlRuleValidator.NormalizeNode(overrideCondition);
            var errs = new List<string>();
            SlRuleValidator.ValidateCondition(normalizedCondition, errs, depth: 0);
            if (errs.Count > 0)
            {
                validationErrors = errs;
                return null;
            }

            return GeneralSlRuleEvaluator.Evaluate(record, normalizedCondition);
        }

        return GeneralSlRuleEvaluator.Evaluate(record, GeneralSlRuntimeHost.GetRulesDocument());
    }

    public AbyssNavStatusSnapshot GetAbyssNavStatus() => AbyssNavRuntimeHost.GetStatusSnapshot();

    public AbyssNavStatusSnapshot UpdateAbyssNavSettings(
        bool? enabled,
        int? tripleTicketStartFloor,
        bool? enableSmartTripleTicket,
        int? targetFloorLimit,
        bool clearTargetFloorLimit) =>
        UpdateAbyssNavSettings(
            enabled,
            tripleTicketStartFloor,
            enableSmartTripleTicket,
            targetFloorLimit,
            clearTargetFloorLimit,
            codePickerObserveOnly: null);

    public AbyssNavStatusSnapshot UpdateAbyssNavSettings(
        bool? enabled,
        int? tripleTicketStartFloor,
        bool? enableSmartTripleTicket,
        int? targetFloorLimit,
        bool clearTargetFloorLimit,
        bool? codePickerObserveOnly) =>
        AbyssNavRuntimeHost.UpdateSettings(
            enabled,
            tripleTicketStartFloor,
            enableSmartTripleTicket,
            targetFloorLimit,
            clearTargetFloorLimit,
            codePickerObserveOnly);

    public AbyssNavStatusSnapshot PauseAbyssNav(string? reason) =>
        AbyssNavRuntimeHost.Pause(string.IsNullOrWhiteSpace(reason) ? "通过 API 暂停自动寻路" : reason.Trim());

    public AbyssMapSnapshot GetAbyssNavMap(AbyssMode? mode) => AbyssNavRuntimeHost.GetMapSnapshot(mode);

    public AbyssCodeCatalogSnapshot GetAbyssCodeCatalog(bool exportToDisk) => AbyssNavRuntimeHost.GetCodeCatalogSnapshot(exportToDisk);

    public AbyssCodePolicyDocument GetAbyssCodePolicy() => AbyssNavRuntimeHost.GetCodePolicyDocument();

    public bool SaveAbyssCodePolicy(
        AbyssCodePolicyDocument document,
        out AbyssCodePolicyDocument? saved,
        out List<string> errors,
        out List<string> warnings) =>
        AbyssNavRuntimeHost.SaveCodePolicyDocument(document, out saved, out errors, out warnings);

    public AbyssCodePolicyProfile GetAbyssCodePolicyProfile(AbyssMode mode) =>
        AbyssNavRuntimeHost.GetCodePolicyProfile(mode);

    public bool UpdateAbyssCodePolicyProfile(
        AbyssMode mode,
        AbyssCodePolicyProfile profile,
        out AbyssCodePolicyProfile? saved,
        out List<string> errors,
        out List<string> warnings) =>
        AbyssNavRuntimeHost.UpdateCodePolicyProfile(mode, profile, out saved, out errors, out warnings);

    public bool CopyAbyssCodePolicy(
        AbyssMode sourceMode,
        AbyssMode targetMode,
        bool clearLists,
        out AbyssCodePolicyDocument? savedDoc,
        out List<string> errors,
        out List<string> warnings) =>
        AbyssNavRuntimeHost.CopyCodePolicy(sourceMode, targetMode, clearLists, out savedDoc, out errors, out warnings);

    public List<AbyssCodePolicyPreset> ListAbyssCodePresets() => AbyssNavRuntimeHost.ListCodePresets();

    public bool CreateAbyssCodePreset(
        AbyssCodePolicyPreset preset,
        out AbyssCodePolicyPreset? created,
        out List<string> errors,
        out List<string> warnings) =>
        AbyssNavRuntimeHost.CreateCodePreset(preset, out created, out errors, out warnings);

    public bool UpdateAbyssCodePreset(
        string presetId,
        AbyssCodePolicyPreset preset,
        out AbyssCodePolicyPreset? saved,
        out List<string> errors,
        out List<string> warnings,
        out bool notFound) =>
        AbyssNavRuntimeHost.UpdateCodePreset(presetId, preset, out saved, out errors, out warnings, out notFound);

    public bool DeleteAbyssCodePreset(string presetId) => AbyssNavRuntimeHost.DeleteCodePreset(presetId);

    public bool ApplyAbyssCodePreset(
        string presetId,
        AbyssMode targetMode,
        bool clearLists,
        out AbyssCodePolicyProfile? applied,
        out List<string> errors,
        out List<string> warnings,
        out bool notFound) =>
        AbyssNavRuntimeHost.ApplyCodePreset(presetId, targetMode, clearLists, out applied, out errors, out warnings, out notFound);

    public AbyssNavStatusSnapshot ResumeAbyssCodePicker() => AbyssNavRuntimeHost.ResumeCodePicker();

    public AbyssCodeEvaluationResult? EvaluateAbyssCodePreview(
        CodeEvaluatePreviewRequest request,
        out List<string> errors) =>
        AbyssNavRuntimeHost.EvaluateCodePreview(request, out errors);

    public AbyssSlRulesDocument GetRulesDocument() => AbyssSlRuntimeHost.GetRulesDocument();

    public bool ReplaceRules(AbyssMode mode, IReadOnlyList<SlRule> rules, out List<string> errors) =>
        AbyssSlRuntimeHost.ReplaceRules(mode, rules, out errors);

    public bool AddRule(AbyssMode mode, SlRule rule, out SlRule? created, out List<string> errors) =>
        AbyssSlRuntimeHost.AddRule(mode, rule, out created, out errors);

    public bool UpdateRule(
        AbyssMode mode,
        string ruleId,
        SlRule rule,
        out SlRule? saved,
        out List<string> errors,
        out bool notFound) =>
        AbyssSlRuntimeHost.UpdateRule(mode, ruleId, rule, out saved, out errors, out notFound);

    public bool SetRuleEnabled(AbyssMode mode, string ruleId, bool enabled, out SlRule? saved) =>
        AbyssSlRuntimeHost.SetRuleEnabled(mode, ruleId, enabled, out saved);

    public bool DeleteRule(AbyssMode mode, string ruleId) =>
        AbyssSlRuntimeHost.DeleteRule(mode, ruleId);

    public bool CopyRule(
        AbyssMode sourceMode,
        string ruleId,
        AbyssMode targetMode,
        string? newName,
        out SlRule? copied) =>
        AbyssSlRuntimeHost.CopyRule(sourceMode, ruleId, targetMode, newName, out copied);

    public SlEvaluationResult? EvaluatePreview(
        AbyssMode? mode,
        int? floorLevel,
        string? battleCategory,
        IReadOnlyList<LootDropEntry>? drops,
        IReadOnlyList<SlRule>? overrideRules,
        long? captureId,
        out string? error)
    {
        error = null;
        LootCaptureRecord record;

        if (captureId.HasValue && captureId.Value > 0)
        {
            LootCaptureRecord? found = FindCaptureById(captureId.Value);
            if (found == null)
            {
                error = $"Capture #{captureId.Value} not found in recent history.";
                return null;
            }

            record = found;
            if (!mode.HasValue && AbyssModeExtensions.TryFromLootSource(found.Source, out AbyssMode inferred))
            {
                mode = inferred;
            }
        }
        else
        {
            AbyssMode resolvedMode = mode ?? AbyssMode.Nether1;
            record = new LootCaptureRecord
            {
                CaptureId = 0,
                Source = resolvedMode == AbyssMode.Nether2 ? nameof(LootSourceKind.Nether2) : nameof(LootSourceKind.Nether1),
                FloorLevel = floorLevel,
                BattleCategory = string.IsNullOrWhiteSpace(battleCategory) ? nameof(LootBattleCategory.Unknown) : battleCategory!,
                Drops = drops != null ? new List<LootDropEntry>(drops) : new List<LootDropEntry>()
            };
        }

        AbyssSlRulesDocument doc = AbyssSlRuntimeHost.GetRulesDocument();
        if (overrideRules != null)
        {
            AbyssMode targetMode = mode ?? AbyssMode.Nether1;
            var normalized = new List<SlRule>(overrideRules.Count);
            for (int i = 0; i < overrideRules.Count; i++)
            {
                if (overrideRules[i] != null)
                {
                    normalized.Add(SlRuleValidator.NormalizeRule(overrideRules[i], assignNewIdIfEmpty: true));
                }
            }

            doc.SetRules(targetMode, normalized);
        }

        return AbyssSlRuleEvaluator.Evaluate(record, doc);
    }

    public IReadOnlyList<LootCaptureRecord> GetRecentLoot(int limit, string? source)
    {
        IReadOnlyList<LootCaptureRecord> all = LootRuntimeHost.GetRecentCaptures();
        var result = new List<LootCaptureRecord>(Math.Min(limit, all.Count));

        for (int i = all.Count - 1; i >= 0 && result.Count < limit; i--)
        {
            LootCaptureRecord record = all[i];
            if (!string.IsNullOrWhiteSpace(source) &&
                !string.Equals(record.Source, source.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result.Add(record);
        }

        return result;
    }

    public LootStatsDocument GetLootStatsSnapshot() => LootRuntimeHost.GetStatsSnapshot();

    public NetherLootStatsBucket GetCombinedLootStats() => LootRuntimeHost.GetCombinedStats();

    public void ClearLootStats(string? bucket) => LootRuntimeHost.ClearStats(bucket);

    public AutomationStatusDto GetAutomationStatus() => Behaviour.GetAutomationStatusSnapshot();

    public AutomationStatusDto UpdateAutomationSettings(UpdateAutomationSettingsRequest request) =>
        Behaviour.UpdateAutomationSettings(request);

    public AutomationStartOutcome StartAutomationFlow(TaskFlowKind flow) =>
        Behaviour.StartAutomationFlowFromApi(flow);

    public AutomationStatusDto StopAutomationFlow(string? reason) =>
        Behaviour.StopAutomationFlowFromApi(reason);

    public AutomationResumeOutcome ResumeAutomationFlow() =>
        Behaviour.ResumeDailyRoutineFromApi();

    public AutomationDiscardOutcome DiscardAutomationCheckpoint(string? reason) =>
        Behaviour.DiscardDailyCheckpointFromApi(reason);

    public EventClearingStatusDto GetEventClearingStatus() =>
        EventClearingRuntimeHost.GetStatusSnapshot();

    public EventClearingCatalogResponse GetEventClearingEvents() =>
        EventClearingRuntimeHost.GetCatalogSnapshot();

    public EventClearingStatusDto UpdateEventClearingSettings(bool? skipStory) =>
        EventClearingRuntimeHost.UpdateSettings(skipStory);

    public EventClearingStartOutcome StartEventClearing(long eventId, bool? skipStory) =>
        EventClearingRuntimeHost.TryStart(eventId, skipStory, () => Behaviour.IsDailyRoutineRunning);

    public EventClearingStatusDto StopEventClearing(string? reason) =>
        EventClearingRuntimeHost.Stop(reason);

    public PluginLogQueryResult GetPluginLogs(
        IReadOnlyCollection<PluginLogLevel>? levels,
        long? afterId,
        string? search,
        int limit) =>
        PluginLogRuntimeHost.Query(levels, afterId, search, limit);

    public PluginLogQueryResult ClearPluginLogs() => PluginLogRuntimeHost.Clear();

    private static LootCaptureRecord? FindCaptureById(long captureId)
    {
        IReadOnlyList<LootCaptureRecord> all = LootRuntimeHost.GetRecentCaptures();
        for (int i = all.Count - 1; i >= 0; i--)
        {
            if (all[i].CaptureId == captureId)
            {
                return all[i];
            }
        }

        return null;
    }

    private static AbyssSlStatusDto BuildAbyssSlStatus()
    {
        AbyssSlRuntimeHost.GetCounters(
            out long evaluated,
            out long kept,
            out long rerolled,
            out long passedThrough,
            out long defeatIntercepted,
            out SlEvaluationResult? lastEval);

        return new AbyssSlStatusDto
        {
            Enabled = PluginConfig.EnableAbyssSl.Value,
            DefeatProtectionEnabled = PluginConfig.EnableAbyssDefeatProtection.Value,
            State = AbyssSlRuntimeHost.State.ToString(),
            StatusMessage = AbyssSlRuntimeHost.StatusMessage,
            IsNetherBattleActive = AbyssSlRuntimeHost.IsNetherBattleActive,
            ActiveMode = AbyssSlRuntimeHost.ActiveBattleMode?.ToKey(),
            IsCombatTimeFrozen = AbyssSlRuntimeHost.IsCombatTimeFrozen,
            TotalEvaluatedCount = evaluated,
            TotalKeepCount = kept,
            TotalRerollCount = rerolled,
            TotalPassThroughCount = passedThrough,
            TotalDefeatInterceptCount = defeatIntercepted,
            LastEvaluation = lastEval
        };
    }

    private static GeneralSlStatusDto BuildGeneralSlStatus()
    {
        GeneralSlRuntimeHost.GetCounters(
            out long evaluated,
            out long kept,
            out long rerolled,
            out long passedThrough,
            out long defeatTriggered,
            out long retryClicked,
            out GeneralSlEvaluationResult? lastEval);

        GeneralSlRulesDocument doc = GeneralSlRuntimeHost.GetRulesDocument();
        int ruleCount = doc.Rules.Count;
        int enabledRuleCount = 0;
        for (int i = 0; i < doc.Rules.Count; i++)
        {
            if (doc.Rules[i]?.Enabled == true)
            {
                enabledRuleCount++;
            }
        }

        return new GeneralSlStatusDto
        {
            Enabled = PluginConfig.EnableGeneralSl.Value,
            State = GeneralSlRuntimeHost.State.ToString(),
            StatusMessage = GeneralSlRuntimeHost.StatusMessage,
            IsBattleActive = GeneralSlRuntimeHost.IsBattleActive,
            ActiveEngine = GeneralSlRuntimeHost.ActiveEngine?.ToKey(),
            ActiveQuestType = GeneralSlRuntimeHost.ActiveQuestType,
            ActiveQuestId = GeneralSlRuntimeHost.ActiveQuestId,
            IsCombatTimeFrozen = GeneralSlRuntimeHost.IsCombatTimeFrozen,
            HasCondition = enabledRuleCount > 0,
            RuleCount = ruleCount,
            EnabledRuleCount = enabledRuleCount,
            TotalEvaluatedCount = evaluated,
            TotalKeepCount = kept,
            TotalRerollCount = rerolled,
            TotalPassThroughCount = passedThrough,
            TotalDefeatTriggeredCount = defeatTriggered,
            TotalRetryClickedCount = retryClicked,
            LastEvaluation = lastEval
        };
    }
}
