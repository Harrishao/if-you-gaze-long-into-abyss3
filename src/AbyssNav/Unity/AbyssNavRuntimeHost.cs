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
    private static readonly AbyssMapSnapshotCache MapCache = new();
    private static AbyssMapSnapshot? _lastLiveMap;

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
    private static bool _codeCatalogWarmedBasic;
    private static bool _codeCatalogWarmedWithAbilities;
    private static float _lastCodeCatalogProbeTime = -999f;
    private static float _masterReadySinceTime = -1f;
    private static string? _lastCatalogWarmError;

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
                // Never silently promote a saved observation session to live input.
                Enabled = loaded.Enabled && !loaded.CodePickerObserveOnly,
                TripleTicketStartFloor = loaded.TripleTicketStartFloor,
                EnableSmartTripleTicket = loaded.EnableSmartTripleTicket,
                TargetFloorLimit = loaded.TargetFloorLimit,
                HasTargetFloorLimit = true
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

    public static bool IsActiveForGlobalGuard
    {
        get
        {
            lock (StateLock)
            {
                return _initialized &&
                       _coordinator.Settings.Enabled &&
                       _coordinator.State is AbyssNavState.Running or AbyssNavState.YieldingToSl;
            }
        }
    }

    public static void LatchErrorPause(string reason)
    {
        AbyssNavStatusSnapshot status;
        bool shouldLog;

        lock (StateLock)
        {
            if (!_initialized || !_coordinator.Settings.Enabled)
            {
                return;
            }

            _coordinator.LatchErrorPause(reason);
            AbyssMode mode = _lastRefreshedMode;
            AbyssTelemetrySnapshot? telemetry = MapCache.TryGet(mode, out AbyssMapSnapshot? map)
                ? map?.Telemetry
                : null;
            status = _coordinator.BuildStatusSnapshot(telemetry, _latestStatus.ActiveMode);
            _latestStatus = status;
            shouldLog = true;
        }

        if (shouldLog)
        {
            Plugin.Log.LogWarning($"[AbyssNav] Latched error pause: {status.StatusMessage}");
        }
    }

    public static void TickMainThread(float unscaledDt, bool isGlobalGuardHandling = false)
    {
        if (!_initialized)
        {
            return;
        }

        _mainThreadId = Thread.CurrentThread.ManagedThreadId;

        try
        {
            TryWarmCodeCatalogCache();

            bool inNetherMap = AbyssStateAndMapReader.IsInNetherMapScene(out NetherType? activeMapType);
            string activeScene = AbyssSlRuntimeHost.SafeActiveSceneName();
            bool inExploration = string.Equals(activeScene, ExplorationSceneName, StringComparison.Ordinal);
            bool isBattleActive = AbyssSlRuntimeHost.IsNetherBattleActive;
            bool isNonNetherBattleActive = GeneralSlRuntimeHost.IsBattleActive;
            bool isSlBusy = AbyssSlRuntimeHost.State != AbyssSlState.Idle;

            NetherType activeType = ResolveActiveNetherType(activeMapType, isBattleActive);
            AbyssMode activeMode = AbyssStateAndMapReader.ToAbyssMode(activeType);

            SyncAbyssPresence(activeScene, inNetherMap, isBattleActive, isSlBusy, isNonNetherBattleActive);

            AbyssSlRulesDocument slRules = AbyssSlRuntimeHost.GetRulesDocument();

            float now = Time.unscaledTime;
            long dirtyVersion = AbyssNavHooks.MapDirtyVersion;
            bool shouldRefreshMap;
            AbyssMapSnapshot? liveMap;
            lock (StateLock)
            {
                shouldRefreshMap =
                    _lastLiveMap == null ||
                    activeMode != _lastRefreshedMode ||
                    dirtyVersion != _lastObservedDirtyVersion ||
                    now - _lastMapRefreshTime >= MapRefreshIntervalSeconds;
                liveMap = _lastLiveMap;
            }

            if (shouldRefreshMap)
            {
                liveMap = AbyssStateAndMapReader.ReadMapSnapshot(activeMode, slRules);
                bool leftAbyss;
                lock (StateLock)
                {
                    MapCache.Update(
                        activeMode,
                        liveMap,
                        activeScene,
                        inNetherMap,
                        isBattleActive,
                        isSlBusy,
                        isNonNetherBattleActive,
                        out leftAbyss);
                    _lastLiveMap = liveMap;
                    _lastRefreshedMode = activeMode;
                    _lastObservedDirtyVersion = dirtyVersion;
                    _lastMapRefreshTime = now;
                }

                if (leftAbyss)
                {
                    AbyssNavHooks.ClearCachedMapModels();
                }
            }

            AbyssTelemetrySnapshot telemetry = liveMap?.Telemetry ?? AbyssStateAndMapReader.ReadTelemetry(activeType);
            AbyssActivePopupSnapshot popupSnap = inExploration
                ? new AbyssActivePopupSnapshot()
                : AbyssStateAndMapReader.ReadActivePopupSnapshot(
                    activeType,
                    slRules,
                    telemetry.FloorLevel ?? liveMap?.FloorLevel);
            bool canAdvanceResult = AbyssSlCoordinator.IsNetherResultScene(activeScene) &&
                                    popupSnap.Kind == AbyssNavPopupKind.None &&
                                    AbyssActionExecutor.CanAdvanceNetherResult();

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
                    ActiveSceneName = activeScene,
                    CanAdvanceNetherResult = canAdvanceResult,
                    IsInNetherMapScene = inNetherMap,
                    IsInExplorationScene = inExploration,
                    IsBattleActive = isBattleActive,
                    IsAbyssSlBusy = isSlBusy,
                    ActivePopup = popupSnap.Kind,
                    HintInstanceId = popupSnap.HintInstanceId,
                    ActivePopupEventOptions = popupSnap.EventOptions,
                    ActivePopupShopItems = popupSnap.ShopItems,
                    ReturnItems = popupSnap.ReturnItems,
                    CodeCandidateCount = popupSnap.CodeCandidateCount,
                    CodeCandidateSummaries = popupSnap.CodeCandidateSummaries,
                    MapSnapshot = liveMap,
                    SlRules = slRules,
                    CodeSelectSnapshot = popupSnap.CodeSelectSnapshot,
                    CodeReplaceListSnapshot = popupSnap.CodeReplaceListSnapshot,
                    CodeReplaceConfirmSnapshot = popupSnap.CodeReplaceConfirmSnapshot,
                    InventorySignature = popupSnap.InventorySignature,
                    IsGlobalGuardHandling = isGlobalGuardHandling,
                    ActivePopupBlockingReason = popupSnap.BlockingReason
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
                    (AbyssCodeTransactionStateMachine.IsCodeTransactionCommandKind(cmd.Kind) ||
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
                        // An API pause can arrive after Tick computed the command.
                        if (!_latestStatus.Enabled) return;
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
            MapCache.Clear();
            _lastLiveMap = null;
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
                bool inNetherMap = AbyssStateAndMapReader.IsInNetherMapScene(out NetherType? activeMapType);
                string activeScene = AbyssSlRuntimeHost.SafeActiveSceneName();
                bool isBattleActive = AbyssSlRuntimeHost.IsNetherBattleActive;
                bool isNonNetherBattleActive = GeneralSlRuntimeHost.IsBattleActive;
                bool isSlBusy = AbyssSlRuntimeHost.State != AbyssSlState.Idle;

                SyncAbyssPresence(activeScene, inNetherMap, isBattleActive, isSlBusy, isNonNetherBattleActive);

                NetherType targetType = requestedMode.HasValue
                    ? AbyssStateAndMapReader.ToNetherType(requestedMode.Value)
                    : ResolveActiveNetherType(activeMapType, isBattleActive);
                AbyssMode mode = AbyssStateAndMapReader.ToAbyssMode(targetType);
                AbyssSlRulesDocument slRules = AbyssSlRuntimeHost.GetRulesDocument();
                AbyssMapSnapshot fresh = AbyssStateAndMapReader.ReadMapSnapshot(mode, slRules);
                AbyssMapSnapshot result;
                bool leftAbyss;
                lock (StateLock)
                {
                    result = MapCache.Update(
                        mode,
                        fresh,
                        activeScene,
                        inNetherMap,
                        isBattleActive,
                        isSlBusy,
                        isNonNetherBattleActive,
                        out leftAbyss);
                    if (leftAbyss)
                    {
                        _lastLiveMap = null;
                    }
                }

                if (leftAbyss)
                {
                    AbyssNavHooks.ClearCachedMapModels();
                }

                return result;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[AbyssNav] GetMapSnapshot refresh error: {ex.Message}");
            }
        }

        lock (StateLock)
        {
            AbyssMode mode = requestedMode ?? _lastRefreshedMode;
            if (MapCache.TryGet(mode, out AbyssMapSnapshot? cached) && cached != null)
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

    private static NetherType ResolveActiveNetherType(NetherType? activeMapType, bool isBattleActive)
    {
        if (activeMapType.HasValue)
        {
            return activeMapType.Value;
        }

        if (isBattleActive && AbyssSlRuntimeHost.ActiveBattleMode is AbyssMode battleMode)
        {
            return AbyssStateAndMapReader.ToNetherType(battleMode);
        }

        return AbyssStateAndMapReader.DetectPreferredNetherType();
    }

    private static void SyncAbyssPresence(
        string activeScene,
        bool inNetherMap,
        bool isBattleActive,
        bool isSlBusy,
        bool isNonNetherBattleActive)
    {
        bool leftAbyss;
        lock (StateLock)
        {
            MapCache.ClearIfLeftAbyss(
                activeScene,
                inNetherMap,
                isBattleActive,
                isSlBusy,
                isNonNetherBattleActive,
                out leftAbyss);
            if (leftAbyss)
            {
                _lastLiveMap = null;
            }
        }

        if (leftAbyss)
        {
            AbyssNavHooks.ClearCachedMapModels();
        }
    }

    public static AbyssCodeCatalogSnapshot GetCodeCatalogSnapshot(bool exportToDisk)
    {
        AbyssCodeCatalogSnapshot snapshot = AbyssCodeCatalogReader.ReadCatalogSnapshot();
        if (snapshot.Available)
        {
            UpdateCachedCatalog(snapshot);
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
            ? store.GetProfileSnapshot(mode)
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
            saved = store.GetProfileSnapshot(mode);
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
            AbyssTelemetrySnapshot? telemetry = MapCache.TryGet(mode, out AbyssMapSnapshot? map)
                ? map?.Telemetry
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

        if (catalogIndex == null &&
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
                if (MapCache.TryGet(mode, out AbyssMapSnapshot? map) && map != null)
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

    private static void TryWarmCodeCatalogCache()
    {
        if (_codeCatalogWarmedWithAbilities)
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

        if (!abilityStoreReady &&
            (_codeCatalogWarmedBasic || now - _masterReadySinceTime < CodeCatalogAbilityWaitTimeoutSeconds))
        {
            return;
        }

        try
        {
            AbyssCodeCatalogSnapshot snapshot = AbyssCodeCatalogReader.ReadCatalogSnapshot();
            if (!snapshot.Available)
            {
                LogCatalogWarmError(snapshot.Error ?? "目录快照不可用");
                return;
            }

            UpdateCachedCatalog(snapshot);
            _lastCatalogWarmError = null;
            Plugin.Log.LogInfo($"[AbyssNav] Code catalog ready: codes={snapshot.TotalCodes}, abilities={snapshot.AbilityResolvedCount}, abilityStoreReady={snapshot.AbilityStoreReady}");
            _codeCatalogWarmedBasic = true;
            if (snapshot.AbilityStoreReady)
            {
                _codeCatalogWarmedWithAbilities = true;
            }
        }
        catch (Exception ex)
        {
            LogCatalogWarmError(ex.Message);
        }
    }

    private static void LogCatalogWarmError(string error)
    {
        if (_lastCatalogWarmError == error)
        {
            return;
        }

        _lastCatalogWarmError = error;
        Plugin.Log.LogWarning($"[AbyssNav] Warm abyss code catalog cache failed: {error}");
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
            AbyssTelemetrySnapshot? telemetry = MapCache.TryGet(mode, out AbyssMapSnapshot? map)
                ? map?.Telemetry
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
            AbyssTelemetrySnapshot? telemetry = MapCache.TryGet(mode, out AbyssMapSnapshot? map)
                ? map?.Telemetry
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
        var defaults = new AbyssNavSettings();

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
        return store?.GetProfileSnapshot(mode);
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
