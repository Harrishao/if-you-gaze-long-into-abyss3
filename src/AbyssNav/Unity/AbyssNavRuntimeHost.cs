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
using Project.Master;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3.AbyssNav.Unity;

public static class AbyssNavRuntimeHost
{
    private const float MapRefreshIntervalSeconds = 0.5f;
    private const string SettingsFileName = "abyss-nav-settings.json";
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
    private static AbyssNavCoordinator _coordinator = new(new PauseForManualCodePicker());
    private static AbyssNavStatusSnapshot _latestStatus = new();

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

            _coordinator = new AbyssNavCoordinator(new PauseForManualCodePicker());
            AbyssNavSettings loaded = LoadSettings(_settingsPath);
            _coordinator.ApplySettings(new AbyssNavSettingsPatch
            {
                Enabled = loaded.Enabled,
                TripleTicketStartFloor = loaded.TripleTicketStartFloor,
                EnableSmartTripleTicket = loaded.EnableSmartTripleTicket,
                TargetFloorLimit = loaded.TargetFloorLimit,
                HasTargetFloorLimit = true
            });

            _latestStatus = _coordinator.BuildStatusSnapshot(null, null);
            _initialized = true;
        }

        AbyssNavHooks.Install();
        AbyssNavSettings s = _coordinator.Settings;
        Plugin.Log.LogInfo(
            $"[AbyssNav] Initialized. enabled={s.Enabled}, tripleStartFloor={s.TripleTicketStartFloor}, " +
            $"smartTriple={s.EnableSmartTripleTicket}, targetFloorLimit={s.TargetFloorLimit?.ToString() ?? "-"}.");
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

            AbyssNavCommand cmd;
            AbyssNavStatusSnapshot status;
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
                    SlRules = slRules
                };

                cmd = _coordinator.Tick(input);
                status = _coordinator.BuildStatusSnapshot(telemetry, activeMode);
                _latestStatus = status;
            }

            if (cmd.Kind != AbyssNavCommandKind.None)
            {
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
        bool clearTargetFloorLimit = false)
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
                HasTargetFloorLimit = clearTargetFloorLimit || targetFloorLimit.HasValue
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
        PlanSummary = src.PlanSummary
    };
}
