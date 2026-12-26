using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using BepInEx;
using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Loot.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using IfYouGazeLongIntoAbyss3.Sl.Unity;
using IfYouGazeLongIntoAbyss3.WebApi.Core;
using Project.Master;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Unity;

public static class AbyssNavRuntimeHost
{
    private const float MapRefreshIntervalSeconds = 0.5f;
    private const string SettingsFileName = "abyss-nav-settings.json";
    private const string PolicyFileName = "abyss-code-policy.json";
    private const string ExplorationSceneName = "Exploration";

    private static readonly object StateLock = new();
    private static readonly Dictionary<AbyssMode, AbyssMapSnapshot> LatestMaps = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static bool _initialized;
    private static int _mainThreadId;
    private static string _dataDir = string.Empty;
    private static string _settingsPath = string.Empty;
    private static AbyssCodePolicyStore? _policyStore;
    private static AbyssCodeCatalogSnapshot? _cachedCatalogSnapshot;
    private static AbyssCodeCatalogIndex? _cachedCatalogIndex;
    private static AbyssNavCoordinator _coordinator = new(new PauseForManualCodePicker());
    private static AbyssNavStatusSnapshot _latestStatus = new();
    private static string _lastObserveLogKey = string.Empty;

    private static float _lastMapRefreshTime = -999f;
    private static long _lastObservedDirtyVersion = -1;
    private static AbyssMode _lastRefreshedMode = AbyssMode.Nether1;

    private const float CodeCatalogProbeIntervalSeconds = 2.0f;
    private const float CodeCatalogAbilityWaitTimeoutSeconds = 10.0f;
    private static bool _codeCatalogAutoExported;
    private static float _lastCodeCatalogProbeTime = -999f;
    private static float _masterReadySinceTime = -1f;

    public static void Initialize()
    {
        var warnings = new List<string>();
        bool shouldInstall;

        lock (StateLock)
        {
            if (_initialized)
            {
                return;
            }

            _mainThreadId = Thread.CurrentThread.ManagedThreadId;

            string dataDir = !string.IsNullOrWhiteSpace(LootRuntimeHost.DataDirectory)
                ? LootRuntimeHost.DataDirectory
                : Path.Combine(Paths.PluginPath, MyPluginInfo.PLUGIN_NAME, "data");
            _dataDir = dataDir;
            _settingsPath = Path.Combine(dataDir, SettingsFileName);

            _policyStore = new AbyssCodePolicyStore(Path.Combine(dataDir, PolicyFileName));
            _policyStore.Load(msg => warnings.Add(msg));

            _coordinator = new AbyssNavCoordinator(
                new WeightedAbyssCodePicker(GetActivePolicyProfileForPicker, GetCachedCatalogIndex));
            AbyssNavSettings loaded = LoadSettings(_settingsPath);
            _coordinator.ApplySettings(new AbyssNavSettingsPatch
            {
                Enabled = loaded.Enabled,
                TripleTicketStartFloor = loaded.TripleTicketStartFloor,
                EnableSmartTripleTicket = loaded.EnableSmartTripleTicket,
                TargetFloorLimit = loaded.TargetFloorLimit,
                HasTargetFloorLimit = true,
                CodePickerObserveOnly = loaded.CodePickerObserveOnly
            });

            _lastObserveLogKey = string.Empty;
            _latestStatus = _coordinator.BuildStatusSnapshot(null, null);
            _initialized = true;
            shouldInstall = true;
        }

        for (int i = 0; i < warnings.Count; i++)
        {
            Plugin.Log.LogWarning(warnings[i]);
        }

        TryLoadCachedCatalogFromDisk(out _, out _);

        if (shouldInstall)
        {
            AbyssNavHooks.Install();
        }

        AbyssNavSettings s = _coordinator.Settings;
        Plugin.Log.LogInfo(
            $"[AbyssNav] Initialized. enabled={s.Enabled}, tripleStartFloor={s.TripleTicketStartFloor}, " +
            $"smartTriple={s.EnableSmartTripleTicket}, targetFloorLimit={s.TargetFloorLimit?.ToString() ?? "-"}, " +
            $"codeObserveOnly={s.CodePickerObserveOnly}.");
    }

    public static void TickMainThread(float unscaledDt)
    {
        if (!_initialized)
        {
            return;
        }

        _mainThreadId = Thread.CurrentThread.ManagedThreadId;

        try
        {
            TryAutoExportCodeCatalog();

            bool inNetherMap = AbyssStateAndMapReader.IsInNetherMapScene(out NetherType? activeMapType);
            NetherType activeType = activeMapType ?? AbyssStateAndMapReader.DetectPreferredNetherType();
            AbyssMode activeMode = AbyssStateAndMapReader.ToAbyssMode(activeType);

            string activeScene = AbyssSlRuntimeHost.SafeActiveSceneName();
            bool inExploration = string.Equals(activeScene, ExplorationSceneName, StringComparison.Ordinal);
            bool isBattleActive = AbyssSlRuntimeHost.IsNetherBattleActive;
            bool isSlBusy = AbyssSlRuntimeHost.State != AbyssSlState.Idle;

            AbyssSlRulesDocument slRules = AbyssSlRuntimeHost.GetRulesDocument();

            float now = Time.unscaledTime;
            long dirtyVersion = AbyssNavHooks.MapDirtyVersion;
            bool shouldRefreshMap;
            AbyssMapSnapshot? mapSnapshot;
            lock (StateLock)
            {
                shouldRefreshMap =
                    !LatestMaps.TryGetValue(activeMode, out mapSnapshot) ||
                    activeMode != _lastRefreshedMode ||
                    dirtyVersion != _lastObservedDirtyVersion ||
                    now - _lastMapRefreshTime >= MapRefreshIntervalSeconds;
            }

            if (shouldRefreshMap)
            {
                mapSnapshot = AbyssStateAndMapReader.ReadMapSnapshot(activeMode, slRules);
                lock (StateLock)
                {
                    LatestMaps[activeMode] = mapSnapshot;
                    _lastRefreshedMode = activeMode;
                    _lastObservedDirtyVersion = dirtyVersion;
                    _lastMapRefreshTime = now;
                }
            }

            AbyssTelemetrySnapshot telemetry = mapSnapshot?.Telemetry ?? AbyssStateAndMapReader.ReadTelemetry(activeType);
            AbyssActivePopupSnapshot popupSnap = inExploration
                ? new AbyssActivePopupSnapshot()
                : AbyssStateAndMapReader.ReadActivePopupSnapshot(
                    activeType,
                    slRules,
                    telemetry.FloorLevel ?? mapSnapshot?.FloorLevel);

            bool activeCodePickerEnabled = GetCodePickerEnabledForMode(activeMode);

            AbyssNavCommand cmd;
            AbyssNavStatusSnapshot status;
            bool mutatedInventory;
            AbyssCodeTransactionState txState;
            bool observeOnly;
            lock (StateLock)
            {
                var input = new AbyssNavFrameInput
                {
                    UnscaledDeltaTime = unscaledDt,
                    IsInNetherMapScene = inNetherMap,
                    IsInExplorationScene = inExploration,
                    IsBattleActive = isBattleActive,
                    IsAbyssSlBusy = isSlBusy,
                    ActivePopup = popupSnap.Kind,
                    ActivePopupEventOptions = popupSnap.EventOptions,
                    ActivePopupShopItems = popupSnap.ShopItems,
                    CodeCandidateCount = popupSnap.CodeCandidateCount,
                    CodeCandidateSummaries = popupSnap.CodeCandidateSummaries,
                    MapSnapshot = mapSnapshot,
                    SlRules = slRules,
                    CodePickerEnabled = activeCodePickerEnabled,
                    CodeSelectSnapshot = popupSnap.CodeSelectSnapshot,
                    CodeReplaceListSnapshot = popupSnap.CodeReplaceListSnapshot,
                    CodeReplaceConfirmSnapshot = popupSnap.CodeReplaceConfirmSnapshot,
                    InventorySignature = popupSnap.InventorySignature
                };

                cmd = _coordinator.Tick(input);
                mutatedInventory = _coordinator.LastTickMutatedInventory;
                txState = _coordinator.CodeTransactionState;
                observeOnly = _coordinator.Settings.CodePickerObserveOnly;
                status = _coordinator.BuildStatusSnapshot(telemetry, activeMode);
                _latestStatus = status;
            }

            if (mutatedInventory)
            {
                AbyssNavHooks.MarkMapDirty();
                Plugin.Log.LogInfo("[AbyssNav] Inventory mutated by code transaction; invalidated map & route cache.");
            }

            if (cmd.Kind != AbyssNavCommandKind.None)
            {
                if (observeOnly &&
                    (IsCodeTransactionCommand(cmd.Kind) ||
                     (cmd.Kind == AbyssNavCommandKind.DismissPopup && txState != AbyssCodeTransactionState.Idle)))
                {
                    string observeKey =
                        $"{activeMode}|{status.CodeTransactionState}|{cmd.Kind}|{cmd.OptionSlotIndex}|{cmd.CodeId}|{cmd.RemoveCodeId}|{cmd.TabIndex}|{cmd.Reason}|{status.LastCodePickSummary}";
                    bool shouldLog;
                    lock (StateLock)
                    {
                        shouldLog = !string.Equals(_lastObserveLogKey, observeKey, StringComparison.Ordinal);
                        if (shouldLog)
                        {
                            _lastObserveLogKey = observeKey;
                        }
                    }

                    if (shouldLog)
                    {
                        Plugin.Log.LogInfo(
                            $"[AbyssNav][CodeObserve] mode={activeMode} state={status.CodeTransactionState} cmd={cmd.Kind} " +
                            $"slot={cmd.OptionSlotIndex} codeId={cmd.CodeId} removeId={cmd.RemoveCodeId} tab={cmd.TabIndex} " +
                            $"reason={cmd.Reason} summary={status.LastCodePickSummary}");
                    }
                }
                else
                {
                    lock (StateLock)
                    {
                        _lastObserveLogKey = string.Empty;
                    }

                    bool ok = AbyssActionExecutor.Execute(cmd, activeType);
                    if (!ok)
                    {
                        Plugin.Log.LogWarning($"[AbyssNav] Command {cmd.Kind} did not execute ({cmd.Reason}).");
                        lock (StateLock)
                        {
                            _coordinator.NotifyCommandExecutionFailed(cmd);
                            _latestStatus = _coordinator.BuildStatusSnapshot(telemetry, activeMode);
                        }
                    }
                }
            }
            else if (txState == AbyssCodeTransactionState.Idle)
            {
                lock (StateLock)
                {
                    _lastObserveLogKey = string.Empty;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[AbyssNav] TickMainThread error: {ex.Message}");
        }
    }

    public static void Shutdown()
    {
        lock (StateLock)
        {
            if (!_initialized)
            {
                return;
            }

            _coordinator.Pause("插件卸载，自动寻路已停止");
            _latestStatus = _coordinator.BuildStatusSnapshot(null, null);
            _lastObserveLogKey = string.Empty;
            AbyssNavHooks.ClearCaches();
            _initialized = false;
        }
    }

    public static AbyssNavStatusSnapshot GetStatusSnapshot()
    {
        lock (StateLock)
        {
            return CloneStatus(_latestStatus);
        }
    }

    public static AbyssMapSnapshot GetMapSnapshot(AbyssMode? requestedMode)
    {
        if (Thread.CurrentThread.ManagedThreadId == _mainThreadId)
        {
            try
            {
                NetherType targetType = requestedMode.HasValue
                    ? AbyssStateAndMapReader.ToNetherType(requestedMode.Value)
                    : AbyssStateAndMapReader.DetectPreferredNetherType();
                AbyssMode mode = AbyssStateAndMapReader.ToAbyssMode(targetType);
                AbyssSlRulesDocument slRules = AbyssSlRuntimeHost.GetRulesDocument();
                AbyssMapSnapshot fresh = AbyssStateAndMapReader.ReadMapSnapshot(mode, slRules);
                lock (StateLock)
                {
                    LatestMaps[mode] = fresh;
                }
                return fresh;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[AbyssNav] GetMapSnapshot refresh error: {ex.Message}");
            }
        }

        lock (StateLock)
        {
            AbyssMode mode = requestedMode ?? _lastRefreshedMode;
            if (LatestMaps.TryGetValue(mode, out AbyssMapSnapshot? cached))
            {
                return cached;
            }

            return new AbyssMapSnapshot
            {
                Available = false,
                Mode = mode,
                Error = "尚未采集到该模式的地图快照"
            };
        }
    }

    public static AbyssCodeCatalogSnapshot GetCodeCatalogSnapshot(bool exportToDisk)
    {
        AbyssCodeCatalogSnapshot snapshot = AbyssCodeCatalogReader.ReadCatalogSnapshot();
        if (snapshot.Available)
        {
            UpdateCachedCatalog(snapshot);
        }

        if (exportToDisk && snapshot.Available && !string.IsNullOrWhiteSpace(_dataDir))
        {
            try
            {
                AbyssCodeCatalogReader.ExportToFiles(snapshot, _dataDir);
                Plugin.Log.LogInfo(
                    $"[AbyssNav] Exported abyss code catalog: codes={snapshot.TotalCodes}, resolved={snapshot.AbilityResolvedCount}, categorySkills={snapshot.CategorySkills.Count} -> {snapshot.ExportedMarkdownPath}");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[AbyssNav] Failed to export abyss code catalog: {ex.Message}");
            }
        }

        return snapshot;
    }

    public static AbyssCodePolicyDocument GetCodePolicyDocument()
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        return store != null ? store.GetSnapshot() : AbyssCodePolicyDocument.CreateDefault();
    }

    public static bool SaveCodePolicyDocument(
        AbyssCodePolicyDocument document,
        out AbyssCodePolicyDocument? saved,
        out List<string> errors,
        out List<string> warnings)
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        if (store == null)
        {
            saved = null;
            errors = new List<string> { "代码抓取策略存储尚未初始化" };
            warnings = new List<string>();
            return false;
        }

        AbyssCodeCatalogSnapshot? cachedCatalog = GetCachedCatalogSnapshot();
        if (store.SaveDocument(document, cachedCatalog, out errors, out warnings, msg => Plugin.Log.LogWarning(msg)))
        {
            saved = store.GetSnapshot();
            return true;
        }

        saved = null;
        return false;
    }

    public static AbyssCodePolicyProfile GetCodePolicyProfile(AbyssMode mode)
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        return store != null
            ? store.GetSnapshot().GetProfile(mode)
            : AbyssCodePolicyDocument.CreateDefaultProfile(mode);
    }

    public static bool UpdateCodePolicyProfile(
        AbyssMode mode,
        AbyssCodePolicyProfile profile,
        out AbyssCodePolicyProfile? saved,
        out List<string> errors,
        out List<string> warnings)
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        if (store == null)
        {
            saved = null;
            errors = new List<string> { "代码抓取策略存储尚未初始化" };
            warnings = new List<string>();
            return false;
        }

        AbyssCodeCatalogSnapshot? cachedCatalog = GetCachedCatalogSnapshot();
        if (store.UpdateProfile(mode, profile, cachedCatalog, out errors, out warnings, msg => Plugin.Log.LogWarning(msg)))
        {
            saved = store.GetSnapshot().GetProfile(mode);
            return true;
        }

        saved = null;
        return false;
    }

    public static bool CopyCodePolicy(
        AbyssMode sourceMode,
        AbyssMode targetMode,
        bool clearLists,
        out AbyssCodePolicyDocument? savedDoc,
        out List<string> errors,
        out List<string> warnings)
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        if (store == null)
        {
            savedDoc = null;
            errors = new List<string> { "代码抓取策略存储尚未初始化" };
            warnings = new List<string>();
            return false;
        }

        if (store.CopyProfileWeights(sourceMode, targetMode, clearLists, out errors, out warnings, msg => Plugin.Log.LogWarning(msg)))
        {
            savedDoc = store.GetSnapshot();
            return true;
        }

        savedDoc = null;
        return false;
    }

    public static List<AbyssCodePolicyPreset> ListCodePresets()
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        return store != null ? store.ListPresets() : AbyssCodePolicyDocument.CreateDefault().Presets;
    }

    public static bool CreateCodePreset(
        AbyssCodePolicyPreset preset,
        out AbyssCodePolicyPreset? created,
        out List<string> errors,
        out List<string> warnings)
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        if (store == null)
        {
            created = null;
            errors = new List<string> { "代码抓取策略存储尚未初始化" };
            warnings = new List<string>();
            return false;
        }

        AbyssCodeCatalogSnapshot? cachedCatalog = GetCachedCatalogSnapshot();
        return store.CreatePreset(preset, cachedCatalog, out created, out errors, out warnings, msg => Plugin.Log.LogWarning(msg));
    }

    public static bool UpdateCodePreset(
        string presetId,
        AbyssCodePolicyPreset preset,
        out AbyssCodePolicyPreset? saved,
        out List<string> errors,
        out List<string> warnings,
        out bool notFound)
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        if (store == null)
        {
            saved = null;
            notFound = false;
            errors = new List<string> { "代码抓取策略存储尚未初始化" };
            warnings = new List<string>();
            return false;
        }

        AbyssCodeCatalogSnapshot? cachedCatalog = GetCachedCatalogSnapshot();
        return store.UpdatePreset(presetId, preset, cachedCatalog, out saved, out errors, out warnings, out notFound, msg => Plugin.Log.LogWarning(msg));
    }

    public static bool DeleteCodePreset(string presetId)
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        return store != null && store.DeletePreset(presetId, msg => Plugin.Log.LogWarning(msg));
    }

    public static bool ApplyCodePreset(
        string presetId,
        AbyssMode targetMode,
        bool clearLists,
        out AbyssCodePolicyProfile? applied,
        out List<string> errors,
        out List<string> warnings,
        out bool notFound)
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        if (store == null)
        {
            applied = null;
            notFound = false;
            errors = new List<string> { "代码抓取策略存储尚未初始化" };
            warnings = new List<string>();
            return false;
        }

        AbyssCodeCatalogSnapshot? cachedCatalog = GetCachedCatalogSnapshot();
        return store.ApplyPresetToMode(presetId, targetMode, cachedCatalog, clearLists, out applied, out errors, out warnings, out notFound, msg => Plugin.Log.LogWarning(msg));
    }

    public static AbyssNavStatusSnapshot ResumeCodePicker()
    {
        AbyssNavStatusSnapshot status;
        lock (StateLock)
        {
            _coordinator.ResumeCodePicker();
            AbyssMode mode = _lastRefreshedMode;
            AbyssTelemetrySnapshot? telemetry = LatestMaps.TryGetValue(mode, out AbyssMapSnapshot? map)
                ? map.Telemetry
                : null;
            status = _coordinator.BuildStatusSnapshot(telemetry, _latestStatus.ActiveMode);
            _latestStatus = status;
        }

        return CloneStatus(status);
    }

    public static AbyssCodeEvaluationResult? EvaluateCodePreview(
        CodeEvaluatePreviewRequest request,
        out List<string> errors)
    {
        errors = new List<string>();
        if (request == null)
        {
            errors.Add("Request body is required.");
            return null;
        }

        AbyssCodeCatalogSnapshot? cachedSnapshot;
        AbyssCodeCatalogIndex? catalogIndex;
        lock (StateLock)
        {
            cachedSnapshot = _cachedCatalogSnapshot;
            catalogIndex = _cachedCatalogIndex;
        }

        if (catalogIndex == null)
        {
            if (!TryLoadCachedCatalogFromDisk(out cachedSnapshot, out catalogIndex) &&
                Thread.CurrentThread.ManagedThreadId == _mainThreadId &&
                AbyssCodeCatalogReader.IsMasterReady(out _))
            {
                AbyssCodeCatalogSnapshot fresh = GetCodeCatalogSnapshot(exportToDisk: false);
                if (fresh.Available)
                {
                    cachedSnapshot = fresh;
                    catalogIndex = GetCachedCatalogIndex();
                }
            }
        }

        if (catalogIndex == null)
        {
            errors.Add("深渊代码目录尚未就绪");
            return null;
        }

        AbyssMode mode = AbyssMode.Nether1;
        if (!string.IsNullOrWhiteSpace(request.Mode) &&
            !AbyssModeExtensions.TryParseMode(request.Mode.Trim(), out mode))
        {
            errors.Add($"Invalid mode '{request.Mode}'. Expected 'nether1' or 'nether2'.");
            return null;
        }

        AbyssCodePolicyProfile profile;
        if (request.Profile != null)
        {
            AbyssCodePolicyProfile normalized = AbyssCodePolicyValidator.NormalizeProfile(request.Profile);
            AbyssCodePolicyValidationResult valResult = AbyssCodePolicyValidator.ValidateProfile(
                mode.ToKey(),
                normalized,
                cachedSnapshot);
            if (!valResult.IsValid)
            {
                errors.AddRange(valResult.Errors);
                return null;
            }

            profile = normalized;
        }
        else
        {
            profile = GetCodePolicyProfile(mode);
        }

        var ownedCodes = new List<AbyssOwnedCodeSnapshot>();
        var ownedById = new Dictionary<long, int>();
        if (request.OwnedCodes != null)
        {
            for (int i = 0; i < request.OwnedCodes.Count; i++)
            {
                AbyssOwnedCodeSnapshot? owned = request.OwnedCodes[i];
                if (owned == null)
                {
                    continue;
                }

                ownedCodes.Add(new AbyssOwnedCodeSnapshot
                {
                    CodeId = owned.CodeId,
                    Level = owned.Level,
                    MaxLevel = owned.MaxLevel,
                    Category = owned.Category,
                    IsHappening = owned.IsHappening,
                    CanRemoveOnReplace = owned.CanRemoveOnReplace,
                    IsInteractable = owned.IsInteractable,
                    IsSelected = owned.IsSelected,
                    TabIndex = owned.TabIndex,
                    ModelIndex = owned.ModelIndex,
                    Power = owned.Power
                });

                if (owned.CodeId > 0)
                {
                    ownedById[owned.CodeId] = owned.Level;
                }
            }
        }

        var candidates = new List<AbyssCodeCandidateSnapshot>();
        if (request.Candidates != null)
        {
            for (int i = 0; i < request.Candidates.Count; i++)
            {
                AbyssCodeCandidateSnapshot? candidate = request.Candidates[i];
                if (candidate != null)
                {
                    candidates.Add(candidate);
                }
            }
        }

        if (candidates.Count == 0 && request.CodeIds != null)
        {
            for (int i = 0; i < request.CodeIds.Count; i++)
            {
                long codeId = request.CodeIds[i];
                bool found = catalogIndex.TryGetCode(mode, codeId, out AbyssCodeEntryDto entry);
                int ownedLevel = ownedById.TryGetValue(codeId, out int lv) ? lv : 0;
                int maxLv = found ? AbyssCodeFeatureExtractor.GetEffectiveRuntimeMaxLevel(entry) : 1;
                bool canLevelUp = mode == AbyssMode.Nether2 && ownedLevel > 0 && ownedLevel < maxLv;
                int grantPreviewLevel = mode == AbyssMode.Nether2 && ownedLevel > 0
                    ? Math.Min(ownedLevel + 1, maxLv)
                    : 1;

                candidates.Add(new AbyssCodeCandidateSnapshot
                {
                    SlotIndex = i,
                    CodeId = codeId,
                    IsInteractable = true,
                    OwnedLevel = ownedLevel,
                    GrantPreviewLevel = grantPreviewLevel,
                    CanLevelUp = canLevelUp,
                    IsHappening = found && entry.CodeType == 2
                });
            }
        }

        List<AbyssPartyMemberSnapshot>? partyMembers = request.PartyMembers;
        if (partyMembers == null)
        {
            lock (StateLock)
            {
                if (LatestMaps.TryGetValue(mode, out AbyssMapSnapshot? map))
                {
                    partyMembers = map.Telemetry?.PartyMembers;
                }
            }
        }

        var snapshot = new AbyssCodeSelectPopupSnapshot
        {
            Mode = mode,
            IsReady = true,
            CanReceive = true,
            CanReroll = request.CanReroll,
            RemainingReroll = request.RemainingReroll,
            CanDecline = request.CanDecline,
            IsForcedGrant = request.IsForcedGrant,
            AllowHappeningAsReplaceSource = request.AllowHappeningAsReplaceSource,
            MaxCodeCount = request.MaxCodeCount ?? catalogIndex.GetMaxCodeCount(mode),
            Candidates = candidates,
            OwnedCodes = ownedCodes,
            PartyMembers = partyMembers
        };

        return AbyssCodeScoringEngine.Evaluate(snapshot, profile, catalogIndex);
    }

    private static void TryAutoExportCodeCatalog()
    {
        if (_codeCatalogAutoExported || string.IsNullOrWhiteSpace(_dataDir))
        {
            return;
        }

        float now = Time.unscaledTime;
        if (now - _lastCodeCatalogProbeTime < CodeCatalogProbeIntervalSeconds)
        {
            return;
        }
        _lastCodeCatalogProbeTime = now;

        if (!AbyssCodeCatalogReader.IsMasterReady(out bool abilityStoreReady))
        {
            return;
        }

        if (_masterReadySinceTime < 0f)
        {
            _masterReadySinceTime = now;
        }

        if (!abilityStoreReady && now - _masterReadySinceTime < CodeCatalogAbilityWaitTimeoutSeconds)
        {
            return;
        }

        try
        {
            AbyssCodeCatalogSnapshot snapshot = AbyssCodeCatalogReader.ReadCatalogSnapshot();
            if (!snapshot.Available)
            {
                return;
            }

            UpdateCachedCatalog(snapshot);
            AbyssCodeCatalogReader.ExportToFiles(snapshot, _dataDir);
            _codeCatalogAutoExported = true;
            Plugin.Log.LogInfo(
                $"[AbyssNav] Exported abyss code catalog: codes={snapshot.TotalCodes}, resolved={snapshot.AbilityResolvedCount}, categorySkills={snapshot.CategorySkills.Count}, abilityStoreReady={snapshot.AbilityStoreReady} -> {snapshot.ExportedMarkdownPath}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[AbyssNav] Auto-export abyss code catalog failed: {ex.Message}");
        }
    }

    public static AbyssNavStatusSnapshot UpdateSettings(
        bool? enabled,
        int? tripleTicketStartFloor,
        bool? enableSmartTripleTicket,
        int? targetFloorLimit,
        bool clearTargetFloorLimit = false,
        bool? codePickerObserveOnly = null)
    {
        AbyssNavSettings toSave;
        AbyssNavStatusSnapshot status;

        lock (StateLock)
        {
            _coordinator.ApplySettings(new AbyssNavSettingsPatch
            {
                Enabled = enabled,
                TripleTicketStartFloor = tripleTicketStartFloor,
                EnableSmartTripleTicket = enableSmartTripleTicket,
                TargetFloorLimit = clearTargetFloorLimit ? null : targetFloorLimit,
                HasTargetFloorLimit = clearTargetFloorLimit || targetFloorLimit.HasValue,
                CodePickerObserveOnly = codePickerObserveOnly
            });

            toSave = _coordinator.Settings;
            AbyssMode mode = _lastRefreshedMode;
            AbyssTelemetrySnapshot? telemetry = LatestMaps.TryGetValue(mode, out AbyssMapSnapshot? map)
                ? map.Telemetry
                : null;
            status = _coordinator.BuildStatusSnapshot(telemetry, _latestStatus.ActiveMode);
            _latestStatus = status;
        }

        SaveSettings(_settingsPath, toSave);
        return CloneStatus(status);
    }

    public static AbyssNavStatusSnapshot Pause(string reason)
    {
        bool prevEnabled;
        AbyssNavSettings toSave;
        AbyssNavStatusSnapshot status;

        lock (StateLock)
        {
            prevEnabled = _coordinator.Settings.Enabled;
            _coordinator.Pause(reason);
            toSave = _coordinator.Settings;
            AbyssMode mode = _lastRefreshedMode;
            AbyssTelemetrySnapshot? telemetry = LatestMaps.TryGetValue(mode, out AbyssMapSnapshot? map)
                ? map.Telemetry
                : null;
            status = _coordinator.BuildStatusSnapshot(telemetry, _latestStatus.ActiveMode);
            _latestStatus = status;
        }

        if (prevEnabled != toSave.Enabled)
        {
            SaveSettings(_settingsPath, toSave);
        }

        return CloneStatus(status);
    }

    private static AbyssNavSettings LoadSettings(string path)
    {
        var defaults = new AbyssNavSettings
        {
            Enabled = false,
            TripleTicketStartFloor = 90,
            EnableSmartTripleTicket = true,
            TargetFloorLimit = null
        };

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return defaults;
        }

        try
        {
            string json = File.ReadAllText(path);
            AbyssNavSettings? parsed = JsonSerializer.Deserialize<AbyssNavSettings>(json, JsonOptions);
            if (parsed == null)
            {
                return defaults;
            }

            parsed.TripleTicketStartFloor = Math.Max(1, parsed.TripleTicketStartFloor);
            if (parsed.TargetFloorLimit is <= 0)
            {
                parsed.TargetFloorLimit = null;
            }

            return parsed;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[AbyssNav] Failed to load settings from '{path}': {ex.Message}");
            return defaults;
        }
    }

    private static void SaveSettings(string path, AbyssNavSettings settings)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tmpPath = path + ".tmp";
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(tmpPath, json);
            File.Move(tmpPath, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[AbyssNav] Failed to save settings to '{path}': {ex.Message}");
        }
    }

    private static AbyssCodePolicyStore? GetPolicyStore()
    {
        lock (StateLock)
        {
            return _policyStore;
        }
    }

    private static AbyssCodeCatalogSnapshot? GetCachedCatalogSnapshot()
    {
        lock (StateLock)
        {
            return _cachedCatalogSnapshot;
        }
    }

    private static AbyssCodeCatalogIndex? GetCachedCatalogIndex()
    {
        lock (StateLock)
        {
            return _cachedCatalogIndex;
        }
    }

    private static AbyssCodePolicyProfile? GetActivePolicyProfileForPicker(AbyssMode mode)
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        return store?.GetSnapshot().GetProfile(mode);
    }

    private static bool GetCodePickerEnabledForMode(AbyssMode mode)
    {
        AbyssCodePolicyStore? store = GetPolicyStore();
        return store?.GetSnapshot().GetProfile(mode).Enabled ?? false;
    }

    private static void UpdateCachedCatalog(AbyssCodeCatalogSnapshot snapshot)
    {
        if (!snapshot.Available)
        {
            return;
        }

        AbyssCodeCatalogIndex index = AbyssCodeCatalogIndex.FromSnapshot(snapshot);
        lock (StateLock)
        {
            _cachedCatalogSnapshot = snapshot;
            _cachedCatalogIndex = index;
        }
    }

    private static bool TryLoadCachedCatalogFromDisk(
        out AbyssCodeCatalogSnapshot? snapshot,
        out AbyssCodeCatalogIndex? index)
    {
        snapshot = null;
        index = null;

        string dataDir;
        lock (StateLock)
        {
            dataDir = _dataDir;
        }

        if (string.IsNullOrWhiteSpace(dataDir))
        {
            return false;
        }

        string path = Path.Combine(dataDir, AbyssCodeCatalogReader.JsonFileName);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            string json = File.ReadAllText(path);
            AbyssCodeCatalogSnapshot? parsed = JsonSerializer.Deserialize<AbyssCodeCatalogSnapshot>(
                json,
                AbyssCodeJsonOptions.Indented);
            if (parsed == null || !parsed.Available)
            {
                return false;
            }

            AbyssCodeCatalogIndex builtIndex = AbyssCodeCatalogIndex.FromSnapshot(parsed);
            lock (StateLock)
            {
                _cachedCatalogSnapshot = parsed;
                _cachedCatalogIndex = builtIndex;
            }

            snapshot = parsed;
            index = builtIndex;
            Plugin.Log.LogInfo(
                $"[AbyssNav] Loaded cached abyss code catalog from '{path}': codes={parsed.TotalCodes}.");
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            Plugin.Log.LogWarning($"[AbyssNav] Failed to load cached abyss code catalog from '{path}': {ex.Message}");
            return false;
        }
    }

    private static bool IsCodeTransactionCommand(AbyssNavCommandKind kind) =>
        kind is AbyssNavCommandKind.SelectCodeOption
            or AbyssNavCommandKind.ConfirmCodeReceive
            or AbyssNavCommandKind.RerollCodeOptions
            or AbyssNavCommandKind.DeclineCodeSelect
            or AbyssNavCommandKind.SwitchReplaceTab
            or AbyssNavCommandKind.SelectReplaceThumbnail
            or AbyssNavCommandKind.ClickReplaceOnList
            or AbyssNavCommandKind.ConfirmCodeReplace;

    private static AbyssNavStatusSnapshot CloneStatus(AbyssNavStatusSnapshot src) => new()
    {
        Enabled = src.Enabled,
        State = src.State,
        StatusMessage = src.StatusMessage,
        ActiveMode = src.ActiveMode,
        TripleTicketStartFloor = src.TripleTicketStartFloor,
        EnableSmartTripleTicket = src.EnableSmartTripleTicket,
        TargetFloorLimit = src.TargetFloorLimit,
        FloorLevel = src.FloorLevel,
        ErosionPoint = src.ErosionPoint,
        MaxErosionPoint = src.MaxErosionPoint,
        IsErosionAnomalous = src.IsErosionAnomalous,
        AliveCount = src.AliveCount,
        PartyMemberCount = src.PartyMemberCount,
        MinAliveHpPercent = src.MinAliveHpPercent,
        MaxAliveHpPercent = src.MaxAliveHpPercent,
        UsedTicket = src.UsedTicket,
        EffectiveMultiplier = src.EffectiveMultiplier,
        CanNetherBoost = src.CanNetherBoost,
        TicketCount = src.TicketCount,
        AvailablePlayCount = src.AvailablePlayCount,
        NetherGold = src.NetherGold,
        TreasureKey = src.TreasureKey,
        HasFeasiblePlan = src.HasFeasiblePlan,
        PlanSummary = src.PlanSummary,
        CodePickerEnabled = src.CodePickerEnabled,
        CodePickerObserveOnly = src.CodePickerObserveOnly,
        CodeTransactionState = src.CodeTransactionState,
        BlueNetCount = src.BlueNetCount,
        HasBlue5ErosionSkill = src.HasBlue5ErosionSkill,
        ErosionRiseDelta = src.ErosionRiseDelta,
        ErosionFallDelta = src.ErosionFallDelta,
        HasResolvedErosionModifiers = src.HasResolvedErosionModifiers,
        LastCodePickSummary = src.LastCodePickSummary
    };
}
