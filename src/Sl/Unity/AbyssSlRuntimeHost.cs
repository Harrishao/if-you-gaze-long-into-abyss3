using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Loot.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Project.Ingame.Exploration.AreaState;
using Project.Master;
using Project.Nether;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IfYouGazeLongIntoAbyss3.Sl.Unity;

public static class AbyssSlRuntimeHost
{
    private static readonly NetherBattleGate Gate = new();
    private static readonly AbyssSlCoordinator Coordinator = new();
    private static readonly object StatsLock = new();

    private static bool _initialized;
    private static AbyssSlRulesStore? _rulesStore;
    private static bool _isCombatTimeFrozen;
    private static float _recentReturnWindowRemaining;

    private static long _totalEvaluatedCount;
    private static long _totalKeepCount;
    private static long _totalRerollCount;
    private static long _totalPassThroughCount;
    private static long _totalDefeatInterceptCount;
    private static SlEvaluationResult? _lastEvaluation;

    public static bool IsNetherBattleActive => Gate.IsActive;
    public static AbyssMode? ActiveBattleMode => Gate.IsActive ? Gate.CurrentToken.Mode : null;
    public static bool IsCombatTimeFrozen => _isCombatTimeFrozen;
    public static AbyssSlState State => Coordinator.State;
    public static string StatusMessage => Coordinator.StatusMessage;

    public static bool IsActiveForGlobalGuard =>
        _initialized &&
        PluginConfig.EnableAbyssSl.Value &&
        (Coordinator.State != AbyssSlState.Idle ||
         Gate.IsActive ||
         _recentReturnWindowRemaining > 0f ||
         IsNetherRelatedScene(SafeActiveSceneName()));

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        string dataDir = LootRuntimeHost.DataDirectory;
        if (string.IsNullOrWhiteSpace(dataDir))
        {
            dataDir = Path.Combine(BepInEx.Paths.PluginPath, MyPluginInfo.PLUGIN_NAME, "data");
        }

        _rulesStore = new AbyssSlRulesStore(Path.Combine(dataDir, "abyss-sl-rules.json"));
        AbyssSlRulesDocument loaded = _rulesStore.Load(LogWarning);

        Coordinator.ReadySettleSeconds = Mathf.Clamp(PluginConfig.ReturnReadyBufferSeconds.Value, 0f, 10f);
        Coordinator.TimeoutSeconds = Mathf.Max(5f, PluginConfig.ReturnTimeoutSeconds.Value);

        LootRuntimeHost.OnCaptureProcessed += OnLootCaptureProcessed;
        AbyssDefeatProtectionHooks.Install();

        _initialized = true;
        Plugin.Log.LogInfo(
            $"[AbyssSL] Initialized. rules nether1={loaded.Nether1.Count}, nether2={loaded.Nether2.Count}, " +
            $"enabled={PluginConfig.EnableAbyssSl.Value}, defeatProtection={PluginConfig.EnableAbyssDefeatProtection.Value}");
    }

    public static void OnExplorationStageInitialized(long stagePointer, int questType, int stageType)
    {
        NetherBattleBeginResult result = Gate.BeginBattle(stagePointer, questType, stageType, out NetherBattleToken token);
        if (result == NetherBattleBeginResult.RejectedDuplicateStage)
        {
            return;
        }

        if (result == NetherBattleBeginResult.Activated)
        {
            Coordinator.Abort($"进入 {token.Mode.ToKey()} 战斗，等待掉落判定");
            RestoreCombatTime();
            return;
        }

        Coordinator.Abort("非深渊战斗，SL 门控已重置");
        RestoreCombatTime();
    }

    public static void OnExplorationStageTerminated(long stagePointer)
    {
        if (Gate.EndBattle(stagePointer))
        {
            Coordinator.Abort("战斗实例已销毁，SL 门控已清空");
            RestoreCombatTime();
        }
    }

    public static void OnNonNetherBattleInitialized()
    {
        Gate.Reset();
        Coordinator.Abort("非深渊战斗，SL 门控已清空");
        RestoreCombatTime();
    }

    public static bool TryConsumeDefeatInterception()
    {
        if (!Gate.TryConsumeDefeatInterception())
        {
            return false;
        }

        Interlocked.Increment(ref _totalDefeatInterceptCount);
        Gate.Reset();
        Coordinator.Abort("深渊战败/超时已拦截，正在弹回主界面");
        RestoreCombatTime();
        return true;
    }

    public static void Abort(string reason)
    {
        Gate.CancelReturn();
        Coordinator.Abort(reason);
        RestoreCombatTime();
    }

    public static void TickMainThread(float unscaledDt, bool isGlobalGuardHandling = false)
    {
        if (!_initialized)
        {
            return;
        }

        if (!isGlobalGuardHandling && _recentReturnWindowRemaining > 0f)
        {
            _recentReturnWindowRemaining = Math.Max(0f, _recentReturnWindowRemaining - Math.Max(0f, unscaledDt));
        }

        Coordinator.ReadySettleSeconds = Mathf.Clamp(PluginConfig.ReturnReadyBufferSeconds.Value, 0f, 10f);
        Coordinator.TimeoutSeconds = Mathf.Max(5f, PluginConfig.ReturnTimeoutSeconds.Value);

        if (Coordinator.State == AbyssSlState.Idle)
        {
            if (_isCombatTimeFrozen)
            {
                RestoreCombatTime();
            }

            return;
        }

        string activeScene = SafeActiveSceneName();
        bool isBattleReady = string.Equals(activeScene, AbyssSlCoordinator.BattleSceneName, StringComparison.Ordinal) &&
                             IsBattleAreaReady();
        bool isAuthorized = Gate.IsReturnAuthorized(Coordinator.PendingToken);

        AbyssSlFrameOutput output = Coordinator.Tick(new AbyssSlFrameInput(
            UnscaledDeltaTime: unscaledDt,
            ActiveSceneName: activeScene,
            IsBattleAreaReady: isBattleReady,
            IsSlEnabled: PluginConfig.EnableAbyssSl.Value,
            IsTokenAuthorized: isAuthorized,
            IsGlobalGuardHandling: isGlobalGuardHandling));

        if (output.ShouldFreezeCombatTime)
        {
            FreezeCombatTime();
        }
        else if (_isCombatTimeFrozen && output.Command == AbyssSlStepCommand.None)
        {
            RestoreCombatTime();
        }

        if (output.Command == AbyssSlStepCommand.ExecuteReturnToMap)
        {
            AbyssMode targetMode = output.ReturnMode ?? AbyssMode.Nether1;
            NetherType netherType = targetMode == AbyssMode.Nether2 ? NetherType.Nether2 : NetherType.Nether1;
            try
            {
                RestoreCombatTime();
                Gate.CancelReturn();
                _recentReturnWindowRemaining = 20f;
                NetherUtility.TransitionNetherFloorSelectionScene(netherType, false, null);
                Diagnostics.SettlementTrace.ReturnedToMap();
                Plugin.Log.LogInfo($"[AbyssSL] Returning to {targetMode.ToKey()} map via TransitionNetherFloorSelectionScene.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[AbyssSL] TransitionNetherFloorSelectionScene({netherType}) failed: {ex.Message}");
            }
            finally
            {
                RestoreCombatTime();
            }
        }
    }

    public static void Shutdown()
    {
        if (!_initialized)
        {
            RestoreCombatTime();
            return;
        }

        LootRuntimeHost.OnCaptureProcessed -= OnLootCaptureProcessed;
        Gate.Reset();
        Coordinator.Abort("插件卸载，SL 已停止");
        RestoreCombatTime();
        _initialized = false;
    }

    public static void RestoreCombatTime()
    {
        try
        {
            if (_isCombatTimeFrozen || Time.timeScale == 0f)
            {
                Diagnostics.SettlementTrace.Scale(1f, "abyss");
                Time.timeScale = 1f;
                _isCombatTimeFrozen = false;
            }
        }
        catch
        {
            _isCombatTimeFrozen = false;
        }
    }

    public static void GetCounters(
        out long evaluated,
        out long kept,
        out long rerolled,
        out long passedThrough,
        out long defeatIntercepted,
        out SlEvaluationResult? lastEvaluation)
    {
        evaluated = Interlocked.Read(ref _totalEvaluatedCount);
        kept = Interlocked.Read(ref _totalKeepCount);
        rerolled = Interlocked.Read(ref _totalRerollCount);
        passedThrough = Interlocked.Read(ref _totalPassThroughCount);
        defeatIntercepted = Interlocked.Read(ref _totalDefeatInterceptCount);
        lock (StatsLock)
        {
            lastEvaluation = _lastEvaluation;
        }
    }

    public static AbyssSlRulesDocument GetRulesDocument() =>
        EnsureStore().GetSnapshot();

    public static bool ReplaceRules(AbyssMode mode, IReadOnlyList<SlRule> rules, out List<string> errors) =>
        EnsureStore().ReplaceRules(mode, rules, out errors, LogWarning);

    public static bool AddRule(AbyssMode mode, SlRule rule, out SlRule? created, out List<string> errors) =>
        EnsureStore().AddRule(mode, rule, out created, out errors, LogWarning);

    public static bool UpdateRule(
        AbyssMode mode,
        string ruleId,
        SlRule rule,
        out SlRule? saved,
        out List<string> errors,
        out bool notFound) =>
        EnsureStore().UpdateRule(mode, ruleId, rule, out saved, out errors, out notFound, LogWarning);

    public static bool SetRuleEnabled(AbyssMode mode, string ruleId, bool enabled, out SlRule? saved) =>
        EnsureStore().SetRuleEnabled(mode, ruleId, enabled, out saved, LogWarning);

    public static bool DeleteRule(AbyssMode mode, string ruleId) =>
        EnsureStore().DeleteRule(mode, ruleId, LogWarning);

    public static bool CopyRule(
        AbyssMode sourceMode,
        string ruleId,
        AbyssMode targetMode,
        string? newName,
        out SlRule? copied) =>
        EnsureStore().CopyRule(sourceMode, ruleId, targetMode, newName, out copied, LogWarning);

    private static AbyssSlRulesStore EnsureStore()
    {
        if (_rulesStore != null)
        {
            return _rulesStore;
        }

        string dataDir = !string.IsNullOrWhiteSpace(LootRuntimeHost.DataDirectory)
            ? LootRuntimeHost.DataDirectory
            : Path.Combine(BepInEx.Paths.PluginPath, MyPluginInfo.PLUGIN_NAME, "data");
        _rulesStore = new AbyssSlRulesStore(Path.Combine(dataDir, "abyss-sl-rules.json"));
        _rulesStore.Load(LogWarning);
        return _rulesStore;
    }

    private static void OnLootCaptureProcessed(LootCaptureRecord record, string captureTag)
    {
        try
        {
            if (!LootSourceClassifier.IsNetherSource(record.Source))
            {
                return;
            }

            AbyssSlRulesDocument doc = EnsureStore().GetSnapshot();
            SlEvaluationResult eval = AbyssSlRuleEvaluator.Evaluate(record, doc);

            Interlocked.Increment(ref _totalEvaluatedCount);
            lock (StatsLock)
            {
                _lastEvaluation = eval;
            }

            for (int i = 0; i < eval.Warnings.Count; i++)
            {
                Plugin.Log.LogWarning($"[AbyssSL] {eval.Warnings[i]}");
            }

            Diagnostics.SettlementTrace.Capture(record, eval.Decision);
            switch (eval.Decision)
            {
                case SlDecisionKind.PassThrough:
                    Interlocked.Increment(ref _totalPassThroughCount);
                    if (Coordinator.State != AbyssSlState.Idle)
                    {
                        Abort("无适用规则，放行对局");
                    }

                    break;

                case SlDecisionKind.Keep:
                    Interlocked.Increment(ref _totalKeepCount);
                    Abort(eval.Reason);
                    Plugin.Log.LogInfo($"[AbyssSL] #{record.CaptureId} {eval.Mode?.ToKey()} -> KEEP ({eval.Reason})");
                    break;

                case SlDecisionKind.Reroll:
                    Interlocked.Increment(ref _totalRerollCount);
                    if (!PluginConfig.EnableAbyssSl.Value)
                    {
                        Plugin.Log.LogInfo($"[AbyssSL] #{record.CaptureId} {eval.Mode?.ToKey()} -> REROLL (SL disabled, observe only)");
                        return;
                    }

                    if (!TryParseExplorationStagePointer(captureTag, out long stagePtr))
                    {
                        Plugin.Log.LogWarning($"[AbyssSL] #{record.CaptureId} missing valid exploration stage pointer in captureTag '{captureTag}'; skip return.");
                        return;
                    }

                    NetherBattleToken token = Gate.CurrentToken;
                    if (!token.IsValid || token.StagePointer != stagePtr)
                    {
                        Plugin.Log.LogWarning($"[AbyssSL] #{record.CaptureId} active battle token mismatch (tag={stagePtr:X}, active={token.StagePointer:X}); skip return.");
                        return;
                    }

                    if (!Gate.TryArmReturn(token))
                    {
                        Plugin.Log.LogWarning($"[AbyssSL] #{record.CaptureId} failed to authorize return token; skip return.");
                        return;
                    }

                    Coordinator.ArmReturn(token, eval.Reason);
                    Plugin.Log.LogInfo($"[AbyssSL] #{record.CaptureId} {token.Mode.ToKey()} -> REROLL armed ({eval.Reason})");
                    break;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[AbyssSL] Failed to evaluate capture #{record?.CaptureId}: {ex.Message}");
        }
    }

    private static bool TryParseExplorationStagePointer(string? captureTag, out long stagePointer)
    {
        stagePointer = 0;
        if (string.IsNullOrEmpty(captureTag) || !captureTag.StartsWith("exp:", StringComparison.Ordinal))
        {
            return false;
        }

        int secondColon = captureTag.IndexOf(':', 4);
        if (secondColon <= 4)
        {
            return false;
        }

        string hex = captureTag.Substring(4, secondColon - 4);
        return long.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out stagePointer) && stagePointer != 0;
    }

    private static void FreezeCombatTime()
    {
        try
        {
            if (!_isCombatTimeFrozen)
            {
                Diagnostics.SettlementTrace.Scale(0f, "abyss");
                Time.timeScale = 0f;
                _isCombatTimeFrozen = true;
            }
        }
        catch
        {
            // Defensive: avoid throwing in Update loop.
        }
    }

    private static bool IsBattleAreaReady()
    {
        try
        {
            var managers = Resources.FindObjectsOfTypeAll<ExplorationAreaManager>();
            if (managers == null)
            {
                return false;
            }

            for (int i = 0; i < managers.Length; i++)
            {
                ExplorationAreaManager? manager = managers[i];
                if (manager != null &&
                    manager.gameObject != null &&
                    manager.gameObject.activeInHierarchy &&
                    manager.GetCurrentArea() != null)
                {
                    return true;
                }
            }
        }
        catch
        {
            // Keep waiting safely.
        }

        return false;
    }

    public static string SafeActiveSceneName()
    {
        try
        {
            return SceneManager.GetActiveScene().name ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool IsNetherRelatedScene(string sceneName) =>
        string.Equals(sceneName, "Nether", StringComparison.Ordinal) ||
        string.Equals(sceneName, "NetherTop", StringComparison.Ordinal) ||
        string.Equals(sceneName, AbyssSlCoordinator.BattleSceneName, StringComparison.Ordinal) ||
        string.Equals(sceneName, "Exploration", StringComparison.Ordinal) ||
        AbyssSlCoordinator.IsNetherResultScene(sceneName);

    private static void LogWarning(string message) => Plugin.Log.LogWarning(message);
}
