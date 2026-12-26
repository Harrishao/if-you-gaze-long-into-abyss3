using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;

namespace IfYouGazeLongIntoAbyss3.WebApi.Core;

public sealed record ApiRequest(
    string Method,
    string Path,
    IReadOnlyDictionary<string, string> Query,
    string Body);

public sealed record ApiResponse(
    int StatusCode,
    string BodyJson);

public sealed class ApiErrorBody
{
    public string Error { get; set; } = string.Empty;
    public List<string>? Details { get; set; }
}

public sealed class HealthResponse
{
    public bool Ok { get; set; } = true;
    public string PluginName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public int ApiVersion { get; set; } = 1;
    public DateTimeOffset ServerTimeUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AbyssSlStatusDto
{
    public bool Enabled { get; set; }
    public bool DefeatProtectionEnabled { get; set; }
    public string State { get; set; } = "idle";
    public string StatusMessage { get; set; } = string.Empty;
    public bool IsNetherBattleActive { get; set; }
    public string? ActiveMode { get; set; }
    public bool IsCombatTimeFrozen { get; set; }
    public long TotalEvaluatedCount { get; set; }
    public long TotalKeepCount { get; set; }
    public long TotalRerollCount { get; set; }
    public long TotalPassThroughCount { get; set; }
    public long TotalDefeatInterceptCount { get; set; }
    public SlEvaluationResult? LastEvaluation { get; set; }
}

public sealed class LootStatusDto
{
    public bool CaptureEnabled { get; set; }
    public bool StatsEnabled { get; set; }
    public int RecentCount { get; set; }
    public int MaxHistory { get; set; }
    public long Nether1Battles { get; set; }
    public long Nether2Battles { get; set; }
}

public sealed class AutomationStatusDto
{
    public string Status { get; set; } = "Idle";
    public string? CurrentFlow { get; set; }
    public string? CurrentTask { get; set; }
    public string StatusMessage { get; set; } = string.Empty;
    public bool AutoDismissPopupsEnabled { get; set; }
}

public sealed class PluginStatusResponse
{
    public string ActiveScene { get; set; } = string.Empty;
    public AbyssSlStatusDto AbyssSl { get; set; } = new();
    public AbyssNavStatusSnapshot AbyssNav { get; set; } = new();
    public LootStatusDto Loot { get; set; } = new();
    public AutomationStatusDto Automation { get; set; } = new();
}

public sealed class CatalogModeDto
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
}

public sealed class CatalogRarityDto
{
    public int Value { get; set; }
    public string Label { get; set; } = string.Empty;
}

public sealed class CatalogEquipmentTypeDto
{
    public int Value { get; set; }
    public string Label { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
}

public sealed class CatalogBattleScopeDto
{
    public string Value { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
}

public sealed class CatalogPresetItemDto
{
    public int ContentType { get; set; }
    public long ContentId { get; set; }
    public string Label { get; set; } = string.Empty;
}

public sealed class CatalogResponse
{
    public List<CatalogModeDto> Modes { get; set; } = new();
    public List<CatalogRarityDto> Rarities { get; set; } = new();
    public List<CatalogEquipmentTypeDto> EquipmentTypes { get; set; } = new();
    public List<CatalogBattleScopeDto> BattleScopes { get; set; } = new();
    public List<CatalogPresetItemDto> PresetItems { get; set; } = new();
}

public sealed class ResolvedItemDto
{
    public int ContentType { get; set; }
    public long ContentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Rarity { get; set; }
    public string RarityLabel { get; set; } = string.Empty;
    public bool IsEquipmentBag { get; set; }
    public int? EquipmentType { get; set; }
    public int? BagRank { get; set; }
    public bool IsAppraisalLens { get; set; }
}

public sealed class UpdateAbyssSlSettingsRequest
{
    public bool? Enabled { get; set; }
    public bool? DefeatProtectionEnabled { get; set; }
}

public sealed class PauseAbyssNavRequest
{
    public string? Reason { get; set; }
}

public sealed class CopyCodePolicyRequest
{
    public string? TargetMode { get; set; }
    public bool ClearLists { get; set; }
}

public sealed class ApplyCodePresetRequest
{
    public string? TargetMode { get; set; }
    public bool ClearLists { get; set; }
}

public sealed class CodePolicyWriteResponse
{
    public AbyssCodePolicyDocument Document { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public sealed class CodePolicyProfileWriteResponse
{
    public string Mode { get; set; } = string.Empty;
    public AbyssCodePolicyProfile Profile { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public sealed class CodePolicyCopyResponse
{
    public string SourceMode { get; set; } = string.Empty;
    public string TargetMode { get; set; } = string.Empty;
    public AbyssCodePolicyProfile Profile { get; set; } = new();
    public AbyssCodePolicyDocument Document { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public sealed class CodePresetsListResponse
{
    public int Count { get; set; }
    public List<AbyssCodePolicyPreset> Items { get; set; } = new();
}

public sealed class CodePresetWriteResponse
{
    public AbyssCodePolicyPreset Preset { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public sealed class CodePresetApplyResponse
{
    public string PresetId { get; set; } = string.Empty;
    public string TargetMode { get; set; } = string.Empty;
    public AbyssCodePolicyProfile Profile { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public sealed class CodeEvaluatePreviewRequest
{
    public string? Mode { get; set; }
    public AbyssCodePolicyProfile? Profile { get; set; }
    public List<long>? CodeIds { get; set; }
    public List<AbyssCodeCandidateSnapshot>? Candidates { get; set; }
    public List<AbyssOwnedCodeSnapshot>? OwnedCodes { get; set; }
    public int? MaxCodeCount { get; set; }
    public List<AbyssPartyMemberSnapshot>? PartyMembers { get; set; }
    public bool CanReroll { get; set; }
    public int RemainingReroll { get; set; }
    public bool CanDecline { get; set; } = true;
    public bool IsForcedGrant { get; set; }
    public bool AllowHappeningAsReplaceSource { get; set; }
}

public sealed class ReplaceRulesRequest
{
    public List<SlRule>? Rules { get; set; }
}

public sealed class SetRuleEnabledRequest
{
    public bool? Enabled { get; set; }
}

public sealed class CopyRuleRequest
{
    public string? TargetMode { get; set; }
    public string? NewName { get; set; }
}

public sealed class EvaluatePreviewRequest
{
    public long? CaptureId { get; set; }
    public string? Mode { get; set; }
    public int? FloorLevel { get; set; }
    public string? BattleCategory { get; set; }
    public List<LootDropEntry>? Drops { get; set; }
    public List<SlRule>? Rules { get; set; }
}

public sealed class LootRecentResponse
{
    public int Count { get; set; }
    public List<LootCaptureRecord> Items { get; set; } = new();
}

public sealed class LootStatsResponse
{
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public NetherLootStatsBucket Nether1 { get; set; } = new();
    public NetherLootStatsBucket Nether2 { get; set; } = new();
    public NetherLootStatsBucket Combined { get; set; } = new();
}

public sealed class ClearLootStatsRequest
{
    public string? Bucket { get; set; }
}

public interface IApiBackend
{
    HealthResponse GetHealth();
    PluginStatusResponse GetStatus();
    ResolvedItemDto ResolveItem(long contentId, int? contentType);

    AbyssSlStatusDto UpdateAbyssSlSettings(bool? enabled, bool? defeatProtectionEnabled);
    AbyssSlStatusDto AbortAbyssSl();

    AbyssNavStatusSnapshot GetAbyssNavStatus();
    AbyssNavStatusSnapshot UpdateAbyssNavSettings(
        bool? enabled,
        int? tripleTicketStartFloor,
        bool? enableSmartTripleTicket,
        int? targetFloorLimit,
        bool clearTargetFloorLimit);
    // TEMPORARY Wave 1 default interface implementations so unchanged PluginApiBackend compiles;
    // Wave 2 runtime-host implements all of these directly and removes the defaults.
    AbyssNavStatusSnapshot UpdateAbyssNavSettings(
        bool? enabled,
        int? tripleTicketStartFloor,
        bool? enableSmartTripleTicket,
        int? targetFloorLimit,
        bool clearTargetFloorLimit,
        bool? codePickerObserveOnly) =>
        UpdateAbyssNavSettings(
            enabled,
            tripleTicketStartFloor,
            enableSmartTripleTicket,
            targetFloorLimit,
            clearTargetFloorLimit);
    AbyssNavStatusSnapshot PauseAbyssNav(string? reason);
    AbyssMapSnapshot GetAbyssNavMap(AbyssMode? mode);
    AbyssCodeCatalogSnapshot GetAbyssCodeCatalog(bool exportToDisk);

    AbyssCodePolicyDocument GetAbyssCodePolicy() => throw new NotImplementedException();
    bool SaveAbyssCodePolicy(
        AbyssCodePolicyDocument document,
        out AbyssCodePolicyDocument? saved,
        out List<string> errors,
        out List<string> warnings)
    {
        saved = null;
        errors = new List<string> { "Not implemented." };
        warnings = new List<string>();
        return false;
    }
    AbyssCodePolicyProfile GetAbyssCodePolicyProfile(AbyssMode mode) => throw new NotImplementedException();
    bool UpdateAbyssCodePolicyProfile(
        AbyssMode mode,
        AbyssCodePolicyProfile profile,
        out AbyssCodePolicyProfile? saved,
        out List<string> errors,
        out List<string> warnings)
    {
        saved = null;
        errors = new List<string> { "Not implemented." };
        warnings = new List<string>();
        return false;
    }
    bool CopyAbyssCodePolicy(
        AbyssMode sourceMode,
        AbyssMode targetMode,
        bool clearLists,
        out AbyssCodePolicyDocument? savedDoc,
        out List<string> errors,
        out List<string> warnings)
    {
        savedDoc = null;
        errors = new List<string> { "Not implemented." };
        warnings = new List<string>();
        return false;
    }
    List<AbyssCodePolicyPreset> ListAbyssCodePresets() => throw new NotImplementedException();
    bool CreateAbyssCodePreset(
        AbyssCodePolicyPreset preset,
        out AbyssCodePolicyPreset? created,
        out List<string> errors,
        out List<string> warnings)
    {
        created = null;
        errors = new List<string> { "Not implemented." };
        warnings = new List<string>();
        return false;
    }
    bool UpdateAbyssCodePreset(
        string presetId,
        AbyssCodePolicyPreset preset,
        out AbyssCodePolicyPreset? saved,
        out List<string> errors,
        out List<string> warnings,
        out bool notFound)
    {
        saved = null;
        errors = new List<string> { "Not implemented." };
        warnings = new List<string>();
        notFound = false;
        return false;
    }
    bool DeleteAbyssCodePreset(string presetId) => throw new NotImplementedException();
    bool ApplyAbyssCodePreset(
        string presetId,
        AbyssMode targetMode,
        bool clearLists,
        out AbyssCodePolicyProfile? applied,
        out List<string> errors,
        out List<string> warnings,
        out bool notFound)
    {
        applied = null;
        errors = new List<string> { "Not implemented." };
        warnings = new List<string>();
        notFound = false;
        return false;
    }
    AbyssNavStatusSnapshot ResumeAbyssCodePicker() => throw new NotImplementedException();
    AbyssCodeEvaluationResult? EvaluateAbyssCodePreview(
        CodeEvaluatePreviewRequest request,
        out List<string> errors)
    {
        errors = new List<string> { "Not implemented." };
        return null;
    }

    AbyssSlRulesDocument GetRulesDocument();
    bool ReplaceRules(AbyssMode mode, IReadOnlyList<SlRule> rules, out List<string> errors);
    bool AddRule(AbyssMode mode, SlRule rule, out SlRule? created, out List<string> errors);
    bool UpdateRule(AbyssMode mode, string ruleId, SlRule rule, out SlRule? saved, out List<string> errors, out bool notFound);
    bool SetRuleEnabled(AbyssMode mode, string ruleId, bool enabled, out SlRule? saved);
    bool DeleteRule(AbyssMode mode, string ruleId);
    bool CopyRule(AbyssMode sourceMode, string ruleId, AbyssMode targetMode, string? newName, out SlRule? copied);

    SlEvaluationResult? EvaluatePreview(
        AbyssMode? mode,
        int? floorLevel,
        string? battleCategory,
        IReadOnlyList<LootDropEntry>? drops,
        IReadOnlyList<SlRule>? overrideRules,
        long? captureId,
        out string? error);

    IReadOnlyList<LootCaptureRecord> GetRecentLoot(int limit, string? source);
    LootStatsDocument GetLootStatsSnapshot();
    NetherLootStatsBucket GetCombinedLootStats();
    void ClearLootStats(string? bucket);
}
