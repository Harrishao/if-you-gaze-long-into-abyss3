using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Loot.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Project;
using Project.Api;
using Project.BattleResult;
using Project.Ingame;
using Project.Ingame.Disaster;
using Project.Ingame.Disaster.Sequences;
using Project.Ingame.Exploration;
using Project.Ingame.Exploration.AreaState;
using Project.Outgame;
using Project.Sequences.Arbor;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using DisasterResultTopScene = Project.BattleResult.DisasterResult.TopScene;
using ExplorationResultTopScene = Project.BattleResult.ExplorationResult.TopScene;
using BattleResultSubViewController = Project.BattleResult.Top.SubViewController;

namespace IfYouGazeLongIntoAbyss3.Sl.Unity;

public static class GeneralSlRuntimeHost
{
    private static readonly GeneralBattleGate Gate = new();
    private static readonly GeneralSlCoordinator Coordinator = new();
    private static readonly object StatsLock = new();

    private static bool _initialized;
    private static GeneralSlRulesStore? _rulesStore;
    private static bool _isCombatTimeFrozen;

    private static long _totalEvaluatedCount;
    private static long _totalKeepCount;
    private static long _totalRerollCount;
    private static long _totalPassThroughCount;
    private static long _totalDefeatTriggeredCount;
    private static long _totalRetryClickedCount;
    private static GeneralSlEvaluationResult? _lastEvaluation;

    public static bool IsBattleActive => Gate.IsActive;
    public static GeneralBattleEngineKind? ActiveEngine => Gate.IsActive ? Gate.CurrentToken.Engine : null;
    public static int? ActiveQuestType => Gate.IsActive ? Gate.CurrentToken.QuestType : null;
    public static long? ActiveQuestId => Gate.IsActive ? Gate.CurrentToken.QuestId : null;
    public static bool IsCombatTimeFrozen => _isCombatTimeFrozen;
    public static GeneralSlState State => Coordinator.State;
    public static string StatusMessage => Coordinator.StatusMessage;

    public static bool IsActiveForGlobalGuard =>
        _initialized &&
        PluginConfig.EnableGeneralSl.Value &&
        (Coordinator.State != GeneralSlState.Idle || Gate.IsActive);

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

        _rulesStore = new GeneralSlRulesStore(
            Path.Combine(dataDir, "general-sl-rules.json"),
            Path.Combine(dataDir, "general-sl-condition.json"));
        GeneralSlRulesDocument loaded = _rulesStore.Load(LogWarning);
        int enabledCount = CountEnabledRules(loaded);
        ApplyCoordinatorConfig();

        LootRuntimeHost.OnCaptureProcessed += OnLootCaptureProcessed;

        _initialized = true;
        Plugin.Log.LogInfo(
            $"[GeneralSL] Initialized. rules={loaded.Rules.Count}, enabled={enabledCount}, featureEnabled={PluginConfig.EnableGeneralSl.Value}");
    }

    public static void OnExplorationStageInitialized(long stagePointer, int questType, long questId, int stageType)
    {
        OnStageInitialized(stagePointer, GeneralBattleEngineKind.Exploration, questType, questId, stageType);
    }

    public static void OnDisasterStageInitialized(long stagePointer, int questType, long questId, int stageType)
    {
        OnStageInitialized(stagePointer, GeneralBattleEngineKind.Disaster, questType, questId, stageType);
    }

    public static void OnExplorationStageTerminated(long stagePointer)
    {
        OnStageTerminated(stagePointer);
    }

    public static void OnDisasterStageTerminated(long stagePointer)
    {
        OnStageTerminated(stagePointer);
    }

    public static void Abort(string reason)
    {
        Gate.CancelReroll();
        Coordinator.Abort(reason);
        RestoreCombatTime();
    }

    public static void TickMainThread(float unscaledDt, bool isGlobalGuardHandling = false)
    {
        if (!_initialized)
        {
            return;
        }

        ApplyCoordinatorConfig();

        if (Coordinator.State == GeneralSlState.Idle)
        {
            if (_isCombatTimeFrozen)
            {
                RestoreCombatTime();
            }

            return;
        }

        string activeScene = SafeActiveSceneName();
        GeneralBattleEngineKind pendingEngine = Coordinator.PendingToken.Engine;

        bool isInBattleScene = false;
        bool isBattleReady = false;
        bool isResultScene = false;
        bool isRetryButtonReady = false;
        bool isRetryBlocked = false;
        string retryBlockedReason = string.Empty;
        AppButton? retryButton = null;
        bool isInOutgameHub = false;

        if (Coordinator.State == GeneralSlState.WaitingForRetry)
        {
            isResultScene = IsInResultScene(activeScene, out BattleResultSubViewController? resultSubVc);
            if (isResultScene)
            {
                InspectBattleResultRetry(resultSubVc, out retryButton, out isRetryBlocked, out retryBlockedReason);
                isRetryButtonReady = retryButton != null && !isRetryBlocked;
            }
            else
            {
                isInOutgameHub = IsInOutgameHub(activeScene);
            }
        }
        else
        {
            isInBattleScene = IsInEngineBattleScene(activeScene, pendingEngine);
            isBattleReady = isInBattleScene && IsEngineBattleReady(pendingEngine);
        }

        bool isAuthorized = Gate.IsRerollAuthorized(Coordinator.PendingToken);

        GeneralSlFrameOutput output = Coordinator.Tick(new GeneralSlFrameInput(
            UnscaledDeltaTime: unscaledDt,
            ActiveSceneName: activeScene,
            IsInBattleScene: isInBattleScene,
            IsBattleReady: isBattleReady,
            IsResultScene: isResultScene,
            IsRetryButtonReady: isRetryButtonReady,
            IsRetryBlocked: isRetryBlocked,
            RetryBlockedReason: retryBlockedReason,
            IsInOutgameHub: isInOutgameHub,
            IsSlEnabled: PluginConfig.EnableGeneralSl.Value,
            IsTokenAuthorized: isAuthorized,
            IsGlobalGuardHandling: isGlobalGuardHandling));

        if (output.ShouldFreezeCombatTime)
        {
            FreezeCombatTime();
        }
        else if (_isCombatTimeFrozen && output.Command == GeneralSlStepCommand.None)
        {
            RestoreCombatTime();
        }

        if (output.Command == GeneralSlStepCommand.ExecuteDefeat)
        {
            RestoreCombatTime();
            Gate.CancelReroll();
            GeneralBattleEngineKind targetEngine = output.Engine ?? pendingEngine;
            if (TryTriggerDefeat(targetEngine))
            {
                Interlocked.Increment(ref _totalDefeatTriggeredCount);
                Plugin.Log.LogInfo($"[GeneralSL] Triggered defeat on {targetEngine.ToKey()} battle; waiting for retry.");
            }
            else
            {
                Coordinator.Abort("触发战败失败，已安全取消");
                Plugin.Log.LogWarning($"[GeneralSL] Failed to trigger defeat on {targetEngine.ToKey()} battle; aborted.");
            }
        }
        else if (output.Command == GeneralSlStepCommand.ExecuteClickRetry)
        {
            RestoreCombatTime();
            if (retryButton != null && GameActionExecutor.TryClickAppButton(retryButton, "GeneralSL.Retry"))
            {
                Interlocked.Increment(ref _totalRetryClickedCount);
                Plugin.Log.LogInfo("[GeneralSL] Clicked retry button.");
            }
            else
            {
                Coordinator.Abort("点击再挑战按钮失败，已安全取消");
                Plugin.Log.LogWarning("[GeneralSL] Failed to click retry button; aborted.");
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
        Coordinator.Abort("插件卸载，通用 SL 已停止");
        RestoreCombatTime();
        _initialized = false;
    }

    public static void RestoreCombatTime()
    {
        if (!_isCombatTimeFrozen)
        {
            return;
        }

        try
        {
            if (Time.timeScale == 0f)
            {
                Diagnostics.SettlementTrace.Scale(1f, "general");
                Time.timeScale = 1f;
            }
        }
        catch
        {
            // Defensive: avoid throwing in Update/shutdown loops.
        }
        finally
        {
            _isCombatTimeFrozen = false;
        }
    }

    public static void GetCounters(
        out long evaluated,
        out long kept,
        out long rerolled,
        out long passedThrough,
        out long defeatTriggered,
        out long retryClicked,
        out GeneralSlEvaluationResult? lastEvaluation)
    {
        evaluated = Interlocked.Read(ref _totalEvaluatedCount);
        kept = Interlocked.Read(ref _totalKeepCount);
        rerolled = Interlocked.Read(ref _totalRerollCount);
        passedThrough = Interlocked.Read(ref _totalPassThroughCount);
        defeatTriggered = Interlocked.Read(ref _totalDefeatTriggeredCount);
        retryClicked = Interlocked.Read(ref _totalRetryClickedCount);
        lock (StatsLock)
        {
            lastEvaluation = _lastEvaluation;
        }
    }

    public static GeneralSlRulesDocument GetRulesDocument() =>
        EnsureStore().GetSnapshot();

    public static bool ReplaceRules(
        IReadOnlyList<GeneralSlRule> rules,
        out List<string> errors) =>
        EnsureStore().ReplaceRules(rules, out errors, LogWarning);

    public static bool AddRule(
        GeneralSlRule rule,
        out GeneralSlRule? created,
        out List<string> errors) =>
        EnsureStore().AddRule(rule, out created, out errors, LogWarning);

    public static bool UpdateRule(
        string ruleId,
        GeneralSlRule rule,
        out GeneralSlRule? saved,
        out List<string> errors,
        out bool notFound) =>
        EnsureStore().UpdateRule(ruleId, rule, out saved, out errors, out notFound, LogWarning);

    public static bool SetRuleEnabled(
        string ruleId,
        bool enabled,
        out GeneralSlRule? saved) =>
        EnsureStore().SetRuleEnabled(ruleId, enabled, out saved, LogWarning);

    public static bool DeleteRule(string ruleId) =>
        EnsureStore().DeleteRule(ruleId, LogWarning);

    public static bool CopyRule(
        string ruleId,
        string? newName,
        out GeneralSlRule? copied) =>
        EnsureStore().CopyRule(ruleId, newName, out copied, LogWarning);

    public static GeneralSlConditionDocument GetConditionDocument() =>
        EnsureStore().GetLegacyConditionSnapshot();

    public static bool SaveCondition(
        SlConditionNode? condition,
        out GeneralSlConditionDocument? saved,
        out List<string> errors) =>
        EnsureStore().SaveLegacyCondition(condition, out saved, out errors, LogWarning);

    public static GeneralSlConditionDocument ClearCondition() =>
        EnsureStore().ClearLegacyCondition(LogWarning);

    private static GeneralSlRulesStore EnsureStore()
    {
        if (_rulesStore != null)
        {
            return _rulesStore;
        }

        string dataDir = !string.IsNullOrWhiteSpace(LootRuntimeHost.DataDirectory)
            ? LootRuntimeHost.DataDirectory
            : Path.Combine(BepInEx.Paths.PluginPath, MyPluginInfo.PLUGIN_NAME, "data");
        _rulesStore = new GeneralSlRulesStore(
            Path.Combine(dataDir, "general-sl-rules.json"),
            Path.Combine(dataDir, "general-sl-condition.json"));
        _rulesStore.Load(LogWarning);
        return _rulesStore;
    }

    private static int CountEnabledRules(GeneralSlRulesDocument doc)
    {
        int count = 0;
        for (int i = 0; i < doc.Rules.Count; i++)
        {
            if (doc.Rules[i]?.Enabled == true)
            {
                count++;
            }
        }

        return count;
    }

    private static void ApplyCoordinatorConfig()
    {
        Coordinator.ReadySettleSeconds = Mathf.Clamp(PluginConfig.GeneralSlReadyBufferSeconds.Value, 0f, 10f);
        Coordinator.BattleTimeoutSeconds = Mathf.Max(5f, PluginConfig.GeneralSlBattleTimeoutSeconds.Value);
        Coordinator.RetrySettleSeconds = Mathf.Clamp(PluginConfig.GeneralSlRetrySettleSeconds.Value, 0f, 10f);
        Coordinator.RetryTimeoutSeconds = Mathf.Max(5f, PluginConfig.GeneralSlRetryTimeoutSeconds.Value);
    }

    private static void OnStageInitialized(
        long stagePointer,
        GeneralBattleEngineKind engine,
        int questType,
        long questId,
        int stageType)
    {
        GeneralBattleBeginResult result = Gate.BeginBattle(
            stagePointer,
            engine,
            questType,
            questId,
            stageType,
            out GeneralBattleToken token);

        if (result == GeneralBattleBeginResult.RejectedDuplicateStage)
        {
            return;
        }

        if (result == GeneralBattleBeginResult.Activated)
        {
            Coordinator.Abort($"进入 {token.Engine.ToKey()}/{token.QuestType} 战斗，等待掉落判定");
            RestoreCombatTime();
            return;
        }

        Coordinator.Abort("当前关卡不受通用 SL 管理，门控已重置");
        RestoreCombatTime();
    }

    private static void OnStageTerminated(long stagePointer)
    {
        if (Gate.EndBattle(stagePointer) && Coordinator.State != GeneralSlState.WaitingForRetry)
        {
            Coordinator.Abort("战斗实例已销毁，通用 SL 门控已清空");
            RestoreCombatTime();
        }
    }

    private static void OnLootCaptureProcessed(LootCaptureRecord record, string captureTag)
    {
        try
        {
            if (LootSourceClassifier.IsNetherSource(record.Source))
            {
                return;
            }

            GeneralSlRulesDocument doc = EnsureStore().GetSnapshot();
            GeneralSlEvaluationResult eval = GeneralSlRuleEvaluator.Evaluate(record, doc);

            Interlocked.Increment(ref _totalEvaluatedCount);
            lock (StatsLock)
            {
                _lastEvaluation = eval;
            }

            for (int i = 0; i < eval.Warnings.Count; i++)
            {
                Plugin.Log.LogWarning($"[GeneralSL] {eval.Warnings[i]}");
            }

            switch (eval.Decision)
            {
                case SlDecisionKind.PassThrough:
                    Interlocked.Increment(ref _totalPassThroughCount);
                    if (Coordinator.State is GeneralSlState.WaitingForBattleScene or GeneralSlState.WaitingForBattleReady)
                    {
                        Abort(eval.Reason);
                    }

                    break;

                case SlDecisionKind.Keep:
                    Interlocked.Increment(ref _totalKeepCount);
                    Abort(eval.Reason);
                    Plugin.Log.LogInfo($"[GeneralSL] #{record.CaptureId} {record.Source} -> KEEP ({eval.Reason})");
                    break;

                case SlDecisionKind.Reroll:
                    Interlocked.Increment(ref _totalRerollCount);
                    if (!PluginConfig.EnableGeneralSl.Value)
                    {
                        Plugin.Log.LogInfo($"[GeneralSL] #{record.CaptureId} {record.Source} -> REROLL (disabled, observe only)");
                        return;
                    }

                    if (!TryParseStagePointer(captureTag, out GeneralBattleEngineKind engine, out long stagePtr))
                    {
                        Plugin.Log.LogWarning($"[GeneralSL] #{record.CaptureId} missing valid stage pointer in captureTag '{captureTag}'; skip reroll.");
                        return;
                    }

                    GeneralBattleToken token = Gate.CurrentToken;
                    if (!token.IsValid || token.StagePointer != stagePtr || token.Engine != engine)
                    {
                        Plugin.Log.LogWarning($"[GeneralSL] #{record.CaptureId} active battle token mismatch (tag={engine}/{stagePtr:X}, active={token.Engine}/{token.StagePointer:X}); skip reroll.");
                        return;
                    }

                    if (!Gate.TryArmReroll(token))
                    {
                        Plugin.Log.LogWarning($"[GeneralSL] #{record.CaptureId} failed to authorize reroll token; skip reroll.");
                        return;
                    }

                    Coordinator.ArmReroll(token, eval.Reason);
                    Plugin.Log.LogInfo($"[GeneralSL] #{record.CaptureId} {token.Engine.ToKey()}/{token.QuestType} -> REROLL armed.");
                    break;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[GeneralSL] Failed to evaluate capture #{record?.CaptureId}: {ex.Message}");
        }
    }

    private static bool TryParseStagePointer(
        string? captureTag,
        out GeneralBattleEngineKind engine,
        out long stagePointer)
    {
        engine = GeneralBattleEngineKind.Exploration;
        stagePointer = 0;
        if (string.IsNullOrEmpty(captureTag))
        {
            return false;
        }

        if (captureTag.StartsWith("exp:", StringComparison.Ordinal))
        {
            engine = GeneralBattleEngineKind.Exploration;
        }
        else if (captureTag.StartsWith("dis:", StringComparison.Ordinal))
        {
            engine = GeneralBattleEngineKind.Disaster;
        }
        else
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

    private static bool IsInEngineBattleScene(string activeScene, GeneralBattleEngineKind engine)
    {
        if (engine == GeneralBattleEngineKind.Exploration)
        {
            string expName = string.Empty;
            try
            {
                expName = ExplorationScene.SceneName ?? string.Empty;
            }
            catch
            {
                expName = string.Empty;
            }

            if ((!string.IsNullOrEmpty(expName) && string.Equals(activeScene, expName, StringComparison.Ordinal)) ||
                string.Equals(activeScene, AbyssSlCoordinator.BattleSceneName, StringComparison.Ordinal))
            {
                return true;
            }

            return FindActiveExplorationAreaManager() != null;
        }

        string disName = string.Empty;
        try
        {
            disName = DisasterScene.SceneName ?? string.Empty;
        }
        catch
        {
            disName = string.Empty;
        }

        if (!string.IsNullOrEmpty(disName) && string.Equals(activeScene, disName, StringComparison.Ordinal))
        {
            return true;
        }

        return FindActiveDisasterScene() != null;
    }

    private static bool IsEngineBattleReady(GeneralBattleEngineKind engine)
    {
        if (engine == GeneralBattleEngineKind.Exploration)
        {
            ExplorationAreaManager? manager = FindActiveExplorationAreaManager();
            try
            {
                return manager != null && manager.GetCurrentArea() != null;
            }
            catch
            {
                return false;
            }
        }

        DisasterSequenceManager? disManager = FindActiveDisasterSequenceManager(out _);
        try
        {
            return disManager != null && disManager.IsBattleRunning();
        }
        catch
        {
            return false;
        }
    }

    private static bool TryTriggerDefeat(GeneralBattleEngineKind engine)
    {
        if (engine == GeneralBattleEngineKind.Exploration)
        {
            ExplorationAreaManager? manager = FindActiveExplorationAreaManager();
            if (manager == null)
            {
                return false;
            }

            try
            {
                if (manager.GetCurrentArea() == null)
                {
                    return false;
                }

                manager.ResultDefeat();
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[GeneralSL] ExplorationAreaManager.ResultDefeat failed: {ex.Message}");
                return false;
            }
        }

        DisasterSequenceManager? seqManager = FindActiveDisasterSequenceManager(out DisasterScene? disScene);
        if (seqManager == null)
        {
            return false;
        }

        BattleQuestType questType = BattleQuestType.DisasterQuest;
        try
        {
            if (disScene?._service?.StageDetailData != null)
            {
                questType = disScene._service.StageDetailData.QuestType;
            }
            else if (Coordinator.PendingToken.QuestType > 0)
            {
                questType = (BattleQuestType)Coordinator.PendingToken.QuestType;
            }
        }
        catch
        {
            if (Coordinator.PendingToken.QuestType > 0)
            {
                questType = (BattleQuestType)Coordinator.PendingToken.QuestType;
            }
        }

        try
        {
            ResultSequence.Param? defeatParam = ResultSequence.Param.CreateDefeatParam(questType);
            ISequenceParam? seqParam = defeatParam?.TryCast<ISequenceParam>();
            if (seqParam != null)
            {
                seqManager.ChangeSequenceTo((int)DisasterSequenceType.Result, seqParam);
                return true;
            }

            Plugin.Log.LogWarning("[GeneralSL] ResultSequence.Param did not cast to ISequenceParam; falling back to Retire().");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[GeneralSL] Disaster ChangeSequenceTo(Result, Defeat) failed: {ex.Message}; falling back to Retire().");
        }

        try
        {
            seqManager.Retire();
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[GeneralSL] DisasterSequenceManager.Retire() failed: {ex.Message}");
            return false;
        }
    }

    private static bool IsInResultScene(string activeScene, out BattleResultSubViewController? subVc)
    {
        subVc = FindActiveResultSubViewController();
        if (subVc != null)
        {
            return true;
        }

        string expResultName = string.Empty;
        string disResultName = string.Empty;
        try
        {
            expResultName = ExplorationResultTopScene.SceneName ?? string.Empty;
            disResultName = DisasterResultTopScene.SceneName ?? string.Empty;
        }
        catch
        {
            // Ignore static field lookup errors.
        }

        return (!string.IsNullOrEmpty(expResultName) && string.Equals(activeScene, expResultName, StringComparison.Ordinal)) ||
               string.Equals(activeScene, "ExplorationResult", StringComparison.Ordinal) ||
               (!string.IsNullOrEmpty(disResultName) && string.Equals(activeScene, disResultName, StringComparison.Ordinal)) ||
               string.Equals(activeScene, "DisasterResult", StringComparison.Ordinal);
    }

    private static void InspectBattleResultRetry(
        BattleResultSubViewController? subVc,
        out AppButton? retryButton,
        out bool isBlocked,
        out string blockedReason)
    {
        retryButton = null;
        isBlocked = false;
        blockedReason = string.Empty;

        PopupBase? topPopup = GameStateObserver.ResolveTopMostPopup();
        if (topPopup != null)
        {
            if (topPopup.TryCast<UsePurchasePointPopup>() != null)
            {
                isBlocked = true;
                blockedReason = "出现消耗宝石/补体力确认弹窗，已安全中止再挑战";
            }

            return;
        }

        BattleResultViewControllerBase? current = null;
        try
        {
            current = subVc?._currentBattleResultViewController;
        }
        catch
        {
            current = null;
        }

        if (current != null)
        {
            var others = current.TryCast<OthersBattleResultViewController>();
            if (others != null)
            {
                if (others._model != null)
                {
                    if (IsWinResult(others._model.ResultType))
                    {
                        isBlocked = true;
                        blockedReason = "本场已胜利，不触发再挑战";
                        return;
                    }

                    if (others._model.IsConsumeStamina && !others._model.IsEnoughStamina)
                    {
                        isBlocked = true;
                        blockedReason = "体力不足，停止再挑战";
                        return;
                    }

                    if (!SafeBoolCall(() => others.HasPlayCostForRetry(), fallback: true))
                    {
                        isBlocked = true;
                        blockedReason = "挑战消耗不足，停止再挑战";
                        return;
                    }

                    if (!SafeBoolCall(() => others.CanShowRetryButton(true), fallback: true))
                    {
                        isBlocked = true;
                        blockedReason = "当前关卡不支持再挑战";
                        return;
                    }
                }

                retryButton = GameStateObserver.IsButtonClickable(others._retryButton) ? others._retryButton : null;
                return;
            }

            var unionVc = current.TryCast<UnionRequestQuestBattleResultViewController>();
            if (unionVc != null)
            {
                if (unionVc._model != null)
                {
                    if (IsWinResult(unionVc._model.ResultType))
                    {
                        isBlocked = true;
                        blockedReason = "本场已胜利，不触发再挑战";
                        return;
                    }

                    if (!unionVc._model.HasChallengeCount)
                    {
                        isBlocked = true;
                        blockedReason = "挑战次数不足，停止再挑战";
                        return;
                    }

                    if (unionVc._model.IsConsumeStamina && !unionVc._model.IsEnoughStamina)
                    {
                        isBlocked = true;
                        blockedReason = "体力不足，停止再挑战";
                        return;
                    }
                }

                retryButton = GameStateObserver.IsButtonClickable(unionVc._retryButton) ? unionVc._retryButton : null;
                return;
            }

            var speedRunVc = current.TryCast<SpeedRunEventQuestBattleResultViewController>();
            if (speedRunVc != null)
            {
                if (speedRunVc._model != null)
                {
                    if (IsWinResult(speedRunVc._model.ResultType))
                    {
                        isBlocked = true;
                        blockedReason = "本场已胜利，不触发再挑战";
                        return;
                    }

                    if (speedRunVc._model.IsConsumeStamina && !speedRunVc._model.IsEnoughStamina)
                    {
                        isBlocked = true;
                        blockedReason = "体力不足，停止再挑战";
                        return;
                    }
                }

                retryButton = GameStateObserver.IsButtonClickable(speedRunVc._retryButton) ? speedRunVc._retryButton : null;
                return;
            }

            var recollectionVc = current.TryCast<RecollectionQuestBattleResultViewController>();
            if (recollectionVc != null)
            {
                if (recollectionVc._model != null && IsWinResult(recollectionVc._model.ResultType))
                {
                    isBlocked = true;
                    blockedReason = "本场已胜利，不触发再挑战";
                    return;
                }

                retryButton = GameStateObserver.IsButtonClickable(recollectionVc._retryButton) ? recollectionVc._retryButton : null;
                return;
            }
        }

        // Fallback scan for clickable retry button in unrecognized result views.
        retryButton = FindFallbackRetryButton();
    }

    private static AppButton? FindFallbackRetryButton()
    {
        try
        {
            var buttons = Resources.FindObjectsOfTypeAll<AppButton>();
            if (buttons == null)
            {
                return null;
            }

            for (int i = 0; i < buttons.Length; i++)
            {
                AppButton? button = buttons[i];
                if (!GameStateObserver.IsButtonClickable(button) || button == null || button.gameObject == null)
                {
                    continue;
                }

                string name = button.gameObject.name ?? string.Empty;
                if (name.IndexOf("Button_Retry", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return button;
                }

                var labels = button.gameObject.GetComponentsInChildren<TMP_Text>(false);
                if (labels == null)
                {
                    continue;
                }

                for (int j = 0; j < labels.Length; j++)
                {
                    TMP_Text? label = labels[j];
                    string text = label != null ? (label.text ?? string.Empty) : string.Empty;
                    if (text.IndexOf("再挑戦", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        text.IndexOf("再挑战", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return button;
                    }
                }
            }
        }
        catch
        {
            // Keep waiting safely.
        }

        return null;
    }

    private static bool IsWinResult(BattleResultType resultType) =>
        resultType is BattleResultType.Win or BattleResultType.DefeatWin or BattleResultType.QuestFinish;

    private static bool IsInOutgameHub(string activeScene) =>
        activeScene is "Home" or "QuestSelect" or "Nether" or "NetherTop" or "IdleExploration"
            or "DisasterTop" or "UnionRequest" or "Shop" or "PartyEdit" or "PartyTop"
            or "Gacha" or "MainStory" or "LoginBonus";

    private static ExplorationAreaManager? FindActiveExplorationAreaManager()
    {
        try
        {
            var managers = Resources.FindObjectsOfTypeAll<ExplorationAreaManager>();
            if (managers == null)
            {
                return null;
            }

            for (int i = 0; i < managers.Length; i++)
            {
                ExplorationAreaManager? manager = managers[i];
                if (manager != null && manager.gameObject != null && manager.gameObject.activeInHierarchy)
                {
                    return manager;
                }
            }
        }
        catch
        {
            // Ignore transient lookup issues.
        }

        return null;
    }

    private static DisasterScene? FindActiveDisasterScene()
    {
        try
        {
            var scenes = Resources.FindObjectsOfTypeAll<DisasterScene>();
            if (scenes == null)
            {
                return null;
            }

            for (int i = 0; i < scenes.Length; i++)
            {
                DisasterScene? scene = scenes[i];
                if (scene != null && scene.gameObject != null && scene.gameObject.activeInHierarchy)
                {
                    return scene;
                }
            }
        }
        catch
        {
            // Ignore transient lookup issues.
        }

        return null;
    }

    private static DisasterSequenceManager? FindActiveDisasterSequenceManager(out DisasterScene? scene)
    {
        scene = FindActiveDisasterScene();
        if (scene?._sequenceManager != null &&
            scene._sequenceManager.gameObject != null &&
            scene._sequenceManager.gameObject.activeInHierarchy)
        {
            return scene._sequenceManager;
        }

        try
        {
            var managers = Resources.FindObjectsOfTypeAll<DisasterSequenceManager>();
            if (managers == null)
            {
                return null;
            }

            for (int i = 0; i < managers.Length; i++)
            {
                DisasterSequenceManager? manager = managers[i];
                if (manager != null && manager.gameObject != null && manager.gameObject.activeInHierarchy)
                {
                    return manager;
                }
            }
        }
        catch
        {
            // Ignore transient lookup issues.
        }

        return null;
    }

    private static BattleResultSubViewController? FindActiveResultSubViewController()
    {
        try
        {
            var expScenes = Resources.FindObjectsOfTypeAll<ExplorationResultTopScene>();
            if (expScenes != null)
            {
                for (int i = 0; i < expScenes.Length; i++)
                {
                    ExplorationResultTopScene? top = expScenes[i];
                    if (top != null &&
                        top.gameObject != null &&
                        top.gameObject.activeInHierarchy &&
                        top._battleResultTopSubViewController != null)
                    {
                        return top._battleResultTopSubViewController;
                    }
                }
            }

            var disScenes = Resources.FindObjectsOfTypeAll<DisasterResultTopScene>();
            if (disScenes != null)
            {
                for (int i = 0; i < disScenes.Length; i++)
                {
                    DisasterResultTopScene? top = disScenes[i];
                    if (top != null &&
                        top.gameObject != null &&
                        top.gameObject.activeInHierarchy &&
                        top._battleResultTopSubViewController != null)
                    {
                        return top._battleResultTopSubViewController;
                    }
                }
            }
        }
        catch
        {
            // Ignore transient lookup issues.
        }

        return null;
    }

    private static void FreezeCombatTime()
    {
        try
        {
            if (!_isCombatTimeFrozen)
            {
                Diagnostics.SettlementTrace.Scale(0f, "general");
                Time.timeScale = 0f;
                _isCombatTimeFrozen = true;
            }
        }
        catch
        {
            // Defensive: avoid throwing in Update loop.
        }
    }

    private static bool SafeBoolCall(Func<bool> fn, bool fallback)
    {
        try
        {
            return fn();
        }
        catch
        {
            return fallback;
        }
    }

    private static string SafeActiveSceneName()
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

    private static void LogWarning(string message) => Plugin.Log.LogWarning(message);
}
