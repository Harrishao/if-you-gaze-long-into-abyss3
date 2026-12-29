using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using IfYouGazeLongIntoAbyss3.AbyssNav.Unity;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.Diagnostics;
using IfYouGazeLongIntoAbyss3.EventClearing.Unity;
using IfYouGazeLongIntoAbyss3.Loot.Unity;
using IfYouGazeLongIntoAbyss3.Reappraisal.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using IfYouGazeLongIntoAbyss3.Sl.Unity;
using IfYouGazeLongIntoAbyss3.UI;
using IfYouGazeLongIntoAbyss3.WebApi.Core;
using IfYouGazeLongIntoAbyss3.WebApi.Unity;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3;

public class Behaviour : MonoBehaviour
{
    private static Behaviour? _instance;

    private readonly DailyRoutineCoordinator _coordinator = new();
    private readonly GlobalPopupGuardController _globalPopupGuard = new();
    private readonly AutomationStatusTracker _activityTracker = new();
    private long _automationRunSeq;

    private bool _isPanelVisible;
    private bool _isPanelCollapsed;
    private float _panelX = 15f;
    private float _panelY = 15f;
    private readonly ControlPanelDrag _panelDrag = new();
    private readonly ImGuiRaycastBlocker _uiBlocker = new();
    private float _toastTimer;
    private string _toastText = string.Empty;
    private bool _toastStatus;

    private GUIStyle? _toastBoxStyle;
    private GUIStyle? _toastTextStyle;
    private GUIStyle? _panelBorderStyle;
    private GUIStyle? _panelBoxStyle;
    private GUIStyle? _panelHeaderStyle;
    private GUIStyle? _sectionHeaderStyle;
    private GUIStyle? _panelTextStyle;
    private GUIStyle? _collapseButtonStyle;
    private GUIStyle? _toggleRowOffStyle;
    private GUIStyle? _toggleRowOnStyle;
    private GUIStyle? _toggleTextOffStyle;
    private GUIStyle? _toggleTextOnStyle;
    private GUIStyle? _panelPrimaryButtonStyle;
    private GUIStyle? _panelRewardButtonStyle;
    private GUIStyle? _panelStopButtonStyle;
    private GUIStyle? _panelDisabledButtonStyle;

    private Texture2D? _dividerTexture;
    private Texture2D? _checkboxUncheckedTexture;
    private Texture2D? _checkboxCheckedTexture;
    private Texture2D? _arrowExpandedTexture;
    private Texture2D? _arrowCollapsedTexture;
    private readonly List<Texture2D> _ownedTextures = new();

    public Behaviour(IntPtr ptr) : base(ptr)
    {
    }

    private void Awake()
    {
        _instance = this;
        Plugin.Log.LogInfo("Behaviour initialized.");
    }

    private void OnApplicationQuit()
    {
        LocalApiServer.Stop();
        AbyssNavRuntimeHost.Shutdown();
        EventClearingRuntimeHost.Shutdown();
        GeneralSlRuntimeHost.Shutdown();
        AbyssSlRuntimeHost.Shutdown();
        LootRuntimeHost.Shutdown();
        PluginLogRuntimeHost.Shutdown();
    }

    private void OnDisable()
    {
        WashHost.Stop();
        _panelDrag.Cancel();
        _uiBlocker.Dispose();
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            _panelDrag.Cancel();
        }
    }

    private void OnDestroy()
    {
        _panelDrag.Cancel();
        _uiBlocker.Dispose();
        if (_instance == this)
        {
            _instance = null;
        }

        LocalApiServer.Stop();
        AbyssNavRuntimeHost.Shutdown();
        EventClearingRuntimeHost.Shutdown();
        GeneralSlRuntimeHost.Shutdown();
        AbyssSlRuntimeHost.Shutdown();
        LootRuntimeHost.Shutdown();
        PluginLogRuntimeHost.Shutdown();

        for (int i = 0; i < _ownedTextures.Count; i++)
        {
            if (_ownedTextures[i] != null)
            {
                Destroy(_ownedTextures[i]);
            }
        }
        _ownedTextures.Clear();

        _dividerTexture = null;
        _checkboxUncheckedTexture = null;
        _checkboxCheckedTexture = null;
        _arrowExpandedTexture = null;
        _arrowCollapsedTexture = null;
        _toastBoxStyle = null;
        _toastTextStyle = null;
        _panelBorderStyle = null;
        _panelBoxStyle = null;
        _panelHeaderStyle = null;
        _sectionHeaderStyle = null;
        _panelTextStyle = null;
        _collapseButtonStyle = null;
        _toggleRowOffStyle = null;
        _toggleRowOnStyle = null;
        _toggleTextOffStyle = null;
        _toggleTextOnStyle = null;
        _panelPrimaryButtonStyle = null;
        _panelRewardButtonStyle = null;
        _panelStopButtonStyle = null;
        _panelDisabledButtonStyle = null;
    }

    [HideFromIl2Cpp]
    private bool OtherAutomationRunning() =>
        _coordinator.Status == AutomationRunStatus.Running ||
        EventClearingRuntimeHost.IsActiveForGlobalGuard ||
        AbyssNavRuntimeHost.IsActiveForGlobalGuard ||
        AbyssSlRuntimeHost.IsActiveForGlobalGuard ||
        GeneralSlRuntimeHost.IsActiveForGlobalGuard;

    [HideFromIl2Cpp]
    internal static bool IsDailyRoutineRunning =>
        _instance != null && _instance._coordinator.Status == AutomationRunStatus.Running;

    [HideFromIl2Cpp]
    internal static void ResetGlobalPopupGuardPauseLatch() =>
        _instance?._globalPopupGuard.ResetPauseLatch();

    private void Update()
    {
        float unscaledDt = Time.unscaledDeltaTime;

        WashHost.SetBusy(OtherAutomationRunning());
        LocalApiServer.PumpMainThread();
        WashHost.SetBusy(OtherAutomationRunning());
        bool washing = WashHost.Active;
        if (WashHost.ConsumeStarted() && washing)
        {
            _globalPopupGuard.ResetPauseLatch();
        }
        LootRuntimeHost.PumpMainThread();

        var guardContext = new GlobalPopupGuardContext(
            AutoDismissPopupsEnabled: PluginConfig.EnableAutoDismissPopups.Value,
            DailyRoutineRunning: _coordinator.Status == AutomationRunStatus.Running,
            AbyssNavActive: AbyssNavRuntimeHost.IsActiveForGlobalGuard,
            AbyssSlActive: AbyssSlRuntimeHost.IsActiveForGlobalGuard,
            GeneralSlActive: GeneralSlRuntimeHost.IsActiveForGlobalGuard,
            ReappraisalActive: washing,
            EventClearingActive: EventClearingRuntimeHost.IsActiveForGlobalGuard);

        if (!_globalPopupGuard.TitleStartConsumed && GameStateObserver.IsPostTitleSceneActive())
        {
            _globalPopupGuard.MarkTitleStartConsumed();
        }

        bool isGlobalGuardHandling = false;
        if (guardContext.AnyAutomationActive || guardContext.ReappraisalActive || guardContext.AutoDismissPopupsEnabled)
        {
            GlobalPopupSnapshot guardSnap = GameStateObserver.ObserveGlobalPopupSnapshot();
            if (guardSnap.Kind == GlobalPopupKind.ErrorPopup)
            {
                AbyssSlRuntimeHost.RestoreCombatTime();
                GeneralSlRuntimeHost.RestoreCombatTime();
            }

            GlobalPopupDecision decision = _globalPopupGuard.Tick(
                guardSnap,
                guardContext,
                unscaledDt,
                Mathf.Max(0.55f, PluginConfig.ActionCooldownSeconds.Value));

            isGlobalGuardHandling = decision.InterceptFrame;

            if (decision.TriggerHardPause)
            {
                string pauseReason = decision.PauseReason ?? decision.Description;
                AbyssSlRuntimeHost.RestoreCombatTime();
                GeneralSlRuntimeHost.RestoreCombatTime();

                if (_coordinator.Status == AutomationRunStatus.Running)
                {
                    _coordinator.HaltExternal(pauseReason);
                    OnRoutineFinished(_coordinator.Status);
                    _activityTracker.Observe(_coordinator);
                }

                if (EventClearingRuntimeHost.IsRunning)
                {
                    EventClearingRuntimeHost.HaltExternal(pauseReason);
                }

                if (AbyssNavRuntimeHost.IsActiveForGlobalGuard)
                {
                    AbyssNavRuntimeHost.LatchErrorPause(pauseReason);
                }

                if (AbyssSlRuntimeHost.State != AbyssSlState.Idle)
                {
                    AbyssSlRuntimeHost.Abort(pauseReason);
                }

                if (GeneralSlRuntimeHost.State != GeneralSlState.Idle)
                {
                    GeneralSlRuntimeHost.Abort(pauseReason);
                }

                if (WashHost.Active)
                {
                    WashHost.Stop(pauseReason);
                }

                Plugin.Log.LogWarning($"[GlobalPopupGuard] Hard pause triggered: {pauseReason}");
                _activityTracker.RecordPopupDismissed($"异常拦截: {pauseReason}");
                ShowToast(pauseReason, false);
            }
            else if (decision.Action != GlobalPopupActionKind.None)
            {
                bool guardOk = GameActionExecutor.ExecuteGlobalGuardAction(decision.Action);
                if (!guardOk)
                {
                    Plugin.Log.LogWarning($"[GlobalPopupGuard] Action {decision.Action} returned false ({decision.Description}).");
                }
                else
                {
                    _activityTracker.RecordPopupDismissed(decision.Description);
                }
            }
        }
        else
        {
            _globalPopupGuard.Reset();
        }

        WashHost.Tick(unscaledDt, isGlobalGuardHandling, _globalPopupGuard.StatusMessage);
        AbyssSlRuntimeHost.TickMainThread(unscaledDt, isGlobalGuardHandling);
        GeneralSlRuntimeHost.TickMainThread(unscaledDt, isGlobalGuardHandling);
        AbyssNavRuntimeHost.TickMainThread(unscaledDt, isGlobalGuardHandling);
        EventClearingRuntimeHost.TickMainThread(unscaledDt, isGlobalGuardHandling);

        if (_toastTimer > 0f)
        {
            _toastTimer -= unscaledDt;
        }

        if (Input.GetKeyDown(PluginConfig.TogglePanelKey.Value))
        {
            _isPanelVisible = !_isPanelVisible;
            _panelDrag.Cancel();
        }

        ConsoleLauncher.TickToggleHotkey();

        if (_panelDrag.IsDragging && !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0))
        {
            _panelDrag.Cancel();
        }

        // Run even while no automation is active or Update returns early.
        SyncPanelBlocker();

        if (PluginConfig.EnableDebugDumpHotkey.Value && Input.GetKeyDown(PluginConfig.DumpUiKey.Value))
        {
            _uiBlocker.SetSuppressed(true);
            try
            {
                var (success, toastMessage) = UiHoverDumper.CaptureAndDump();
                ShowToast(toastMessage, success);
            }
            finally
            {
                _uiBlocker.SetSuppressed(false);
            }
        }

        if (_coordinator.Status == AutomationRunStatus.Running && !isGlobalGuardHandling)
        {
            GameScreenState screenState = GameStateObserver.Observe();
            AutomationRunStatus prevStatus = _coordinator.Status;
            AutomationAction action = _coordinator.Tick(screenState, unscaledDt);

            if (action.Kind != AutomationActionKind.None)
            {
                bool ok = GameActionExecutor.Execute(action);
                if (!ok)
                {
                    Plugin.Log.LogWarning($"[Automation] Action {action.Kind} returned false ({action.Description}).");
                    _coordinator.NotifyActionExecutionFailed(action);
                }
            }

            if (_coordinator.Status != prevStatus)
            {
                OnRoutineFinished(_coordinator.Status);
            }

            _activityTracker.Observe(_coordinator);
        }
    }

    private void OnGUI()
    {
        if (_isPanelVisible)
        {
            DrawControlPanel();
        }

        // Apply changes from this IMGUI event (drag/collapse) without waiting for Update.
        SyncPanelBlocker();

        if (_toastTimer > 0f)
        {
            DrawToast();
        }
    }

    [HideFromIl2Cpp]
    private ControlPanelRect GetCurrentPanelRect() => ControlPanelLayout.ComputePanelRect(
        _panelX, _panelY, Screen.width, Screen.height,
        _isPanelCollapsed, _coordinator.SummaryNotes.Count > 0);

    [HideFromIl2Cpp]
    private void SyncPanelBlocker()
    {
        if (Screen.width <= 0 || Screen.height <= 0)
        {
            _uiBlocker.Sync(false, default);
            return;
        }

        _uiBlocker.Sync(_isPanelVisible, GetCurrentPanelRect());
    }

    [HideFromIl2Cpp]
    private ControlPanelRect HandleHeaderDrag(ControlPanelRect panel)
    {
        Event current = Event.current;
        if (current == null)
        {
            return panel;
        }

        if (current.type == EventType.MouseDown && current.button == 0)
        {
            _panelDrag.Cancel();
            if (_panelDrag.TryBegin(panel, current.mousePosition.x, current.mousePosition.y))
            {
                current.Use();
            }
        }
        else if (current.type == EventType.MouseDrag && current.button == 0 && _panelDrag.TryMove(
            current.mousePosition.x, current.mousePosition.y, Screen.width, Screen.height,
            _isPanelCollapsed, _coordinator.SummaryNotes.Count > 0, out ControlPanelRect moved))
        {
            panel = moved;
            current.Use();
        }
        else if (_panelDrag.IsDragging && current.button == 0 &&
                 (current.type == EventType.MouseUp || current.rawType == EventType.MouseUp))
        {
            _panelDrag.Cancel();
            current.Use();
        }

        return panel;
    }

    [HideFromIl2Cpp]
    private void DrawControlPanel()
    {
        if (Screen.width <= 0 || Screen.height <= 0)
        {
            return;
        }

        InitPanelStyles();

        ControlPanelRect panel = HandleHeaderDrag(GetCurrentPanelRect());
        _panelX = panel.X;
        _panelY = panel.Y;
        const float border = ControlPanelLayout.Border;
        float panelX = panel.X + border;
        float panelY = panel.Y + border;
        float panelW = panel.Width - border * 2f;
        float panelH = panel.Height - border * 2f;
        const float pad = ControlPanelLayout.Pad;
        float innerW = panelW - pad * 2f;
        const float sectionTitleHeight = ControlPanelLayout.SectionTitleHeight;
        const float toggleRowStep = ControlPanelLayout.ToggleRowStep;
        const float buttonHeight = ControlPanelLayout.ButtonHeight;
        const float statusHeight = ControlPanelLayout.StatusHeight;
        const float slStatusHeight = ControlPanelLayout.SlStatusHeight;
        const float summaryHeight = ControlPanelLayout.SummaryHeight;

        string summaryText = BuildSummaryDisplay();
        bool hasSummary = !string.IsNullOrEmpty(summaryText);

        GUI.Box(new Rect(panel.X, panel.Y, panel.Width, panel.Height), GUIContent.none, _panelBorderStyle!);
        GUI.Box(new Rect(panelX, panelY, panelW, panelH), GUIContent.none, _panelBoxStyle!);

        float x = panelX + pad;
        float y = panel.Y + (ControlPanelLayout.HeaderHeight - ControlPanelLayout.HeaderContentHeight) * 0.5f;

        ControlPanelRect arrow = ControlPanelLayout.GetCollapseButtonRect(panel);
        var arrowBtnRect = new Rect(arrow.X, arrow.Y, arrow.Width, arrow.Height);
        string headerTitle = _isPanelCollapsed && _coordinator.Status == AutomationRunStatus.Running
            ? $"当你凝视深渊时... [{(_coordinator.CurrentFlow == TaskFlowKind.RewardClaim ? "领奖中" : "日常中")}]"
            : _isPanelCollapsed && _coordinator.HasDailyCheckpoint
                ? "当你凝视深渊时... [日常断点]"
                : "当你凝视深渊时...";

        GUI.Label(
            new Rect(x, y, arrow.X - x - 6f, ControlPanelLayout.HeaderContentHeight),
            new GUIContent(headerTitle),
            _panelHeaderStyle!);

        if (GUI.Button(arrowBtnRect, GUIContent.none, _collapseButtonStyle!))
        {
            _isPanelCollapsed = !_isPanelCollapsed;
            _panelDrag.Cancel();
            return;
        }

        const float arrowIconSize = 13f;
        var arrowIconRect = new Rect(
            arrowBtnRect.x + Mathf.Floor((arrowBtnRect.width - arrowIconSize) * 0.5f),
            arrowBtnRect.y + Mathf.Floor((arrowBtnRect.height - arrowIconSize) * 0.5f),
            arrowIconSize,
            arrowIconSize);
        GUI.DrawTexture(arrowIconRect, _isPanelCollapsed ? _arrowCollapsedTexture! : _arrowExpandedTexture!);

        if (_isPanelCollapsed)
        {
            return;
        }

        y = panel.Y + ControlPanelLayout.HeaderHeight - border;
        GUI.DrawTexture(new Rect(x, y, innerW, 1f), _dividerTexture!);
        y += 8f;

        GUI.Label(new Rect(x, y, innerW, sectionTitleHeight), new GUIContent("日常任务流"), _sectionHeaderStyle!);
        y += sectionTitleHeight + 2f;

        DrawTaskToggle(x, y, innerW, "挂机箱", PluginConfig.EnableIdleRewards);
        y += toggleRowStep;
        DrawTaskToggle(x, y, innerW, "送礼小人", PluginConfig.EnableHomeGifts);
        y += toggleRowStep;
        DrawTaskToggle(x, y, innerW, "每日免费钻", PluginConfig.EnableFreeGems);
        y += toggleRowStep;
        DrawTaskToggle(x, y, innerW, "势力塔", PluginConfig.EnableUnionRequest);
        y += toggleRowStep;
        DrawTaskToggle(x, y, innerW, "灾厄", PluginConfig.EnableDisaster);
        y += toggleRowStep;
        DrawTaskToggle(x, y, innerW, "探索遭遇", PluginConfig.EnableEncounterQuest);
        y += toggleRowStep + 2f;

        DrawFlowButton(x, y, innerW, buttonHeight, TaskFlowKind.DailyRoutine);
        y += buttonHeight + 6f;

        GUI.DrawTexture(new Rect(x, y, innerW, 1f), _dividerTexture!);
        y += 8f;

        GUI.Label(new Rect(x, y, innerW, sectionTitleHeight), new GUIContent("领奖励任务流"), _sectionHeaderStyle!);
        y += sectionTitleHeight + 2f;

        DrawTaskToggle(x, y, innerW, "任务奖励", PluginConfig.EnableMission);
        y += toggleRowStep;
        DrawTaskToggle(x, y, innerW, "邮箱奖励", PluginConfig.EnablePresentBox);
        y += toggleRowStep + 2f;

        DrawFlowButton(x, y, innerW, buttonHeight, TaskFlowKind.RewardClaim);
        y += buttonHeight + 6f;

        GUI.DrawTexture(new Rect(x, y, innerW, 1f), _dividerTexture!);
        y += 8f;

        GUI.Label(new Rect(x, y, innerW, sectionTitleHeight), new GUIContent("深渊 SL"), _sectionHeaderStyle!);
        y += sectionTitleHeight + 2f;

        bool prevAbyssSl = PluginConfig.EnableAbyssSl.Value;
        DrawTaskToggle(x, y, innerW, "深渊 SL（自动返图）", PluginConfig.EnableAbyssSl);
        if (prevAbyssSl && !PluginConfig.EnableAbyssSl.Value)
        {
            AbyssSlRuntimeHost.Abort("深渊 SL 已关闭");
        }

        y += toggleRowStep;
        DrawTaskToggle(x, y, innerW, "战败/超时保护（回主页）", PluginConfig.EnableAbyssDefeatProtection);
        y += toggleRowStep + 2f;

        GUI.Label(new Rect(x, y, innerW, slStatusHeight), new GUIContent(BuildAbyssSlStatusLine()), _panelTextStyle!);
        y += slStatusHeight + 6f;

        GUI.DrawTexture(new Rect(x, y, innerW, 1f), _dividerTexture!);
        y += 8f;

        DrawTaskToggle(x, y, innerW, "自动关弹窗（常驻）", PluginConfig.EnableAutoDismissPopups);
        y += 30f;

        GUI.DrawTexture(new Rect(x, y, innerW, 1f), _dividerTexture!);
        y += 8f;

        string flowLabel = _coordinator.LastFlow.HasValue
            ? DailyRoutineCoordinator.FormatFlowName(_coordinator.LastFlow.Value)
            : "-";

        string taskLabel = _coordinator.CurrentTask.HasValue
            ? DailyRoutineCoordinator.FormatTaskName(_coordinator.CurrentTask.Value)
            : "-";

        string autoDismissLine = PluginConfig.EnableAutoDismissPopups.Value ||
                                 _coordinator.Status == AutomationRunStatus.Running ||
                                 AbyssNavRuntimeHost.IsActiveForGlobalGuard ||
                                 AbyssSlRuntimeHost.IsActiveForGlobalGuard ||
                                 GeneralSlRuntimeHost.IsActiveForGlobalGuard ||
                                 WashHost.Active
            ? $"弹窗助手: {_globalPopupGuard.StatusMessage} (处理 {_globalPopupGuard.TotalHandledCount})"
            : "弹窗助手: 已关闭";

        DailyRoutineCheckpoint? dailyCheckpoint = _coordinator.DailyCheckpoint;
        string statusFirstLine = dailyCheckpoint != null && _coordinator.Status != AutomationRunStatus.Running
            ? $"流程: {flowLabel} | 状态: {FormatRunStatus(_coordinator.Status)} | 断点: {(dailyCheckpoint.CurrentTask.HasValue ? DailyRoutineCoordinator.FormatTaskName(dailyCheckpoint.CurrentTask.Value) : "返回主页")}"
            : $"流程: {flowLabel} | 状态: {FormatRunStatus(_coordinator.Status)} | 当前: {taskLabel}";

        string statusBlock =
            $"{statusFirstLine}\n" +
            $"说明: {_coordinator.StatusMessage}\n" +
            autoDismissLine;

        GUI.Label(new Rect(x, y, innerW, statusHeight), new GUIContent(statusBlock), _panelTextStyle!);

        if (hasSummary)
        {
            y += statusHeight + 4f;
            GUI.Label(new Rect(x, y, innerW, summaryHeight), new GUIContent(summaryText), _panelTextStyle!);
        }
    }

    [HideFromIl2Cpp]
    private void DrawFlowButton(float x, float y, float width, float height, TaskFlowKind flow)
    {
        bool isAnyRunning = _coordinator.Status == AutomationRunStatus.Running;
        bool isThisFlowRunning = isAnyRunning && _coordinator.CurrentFlow == flow;
        bool isBlockedByOtherFlow = isAnyRunning && _coordinator.CurrentFlow != flow;

        if (flow == TaskFlowKind.DailyRoutine && !isThisFlowRunning && _coordinator.HasDailyCheckpoint)
        {
            if (isBlockedByOtherFlow)
            {
                bool prevBlockedEnabled = GUI.enabled;
                GUI.enabled = false;
                GUI.Button(
                    new Rect(x, y, width, height),
                    new GUIContent("继续断点 (领奖励运行中)"),
                    _panelDisabledButtonStyle!);
                GUI.enabled = prevBlockedEnabled;
                return;
            }

            const float gap = 6f;
            float resumeW = Mathf.Floor((width - gap) * 0.58f);
            float discardW = width - gap - resumeW;

            bool resumeClicked = GUI.Button(
                new Rect(x, y, resumeW, height),
                new GUIContent("继续断点"),
                _panelPrimaryButtonStyle!);
            bool discardClicked = GUI.Button(
                new Rect(x + resumeW + gap, y, discardW, height),
                new GUIContent("放弃断点"),
                _panelStopButtonStyle!);

            if (resumeClicked)
            {
                HandleDailyResumeClicked();
            }
            else if (discardClicked)
            {
                HandleDailyDiscardClicked();
            }

            return;
        }

        string label;
        GUIStyle style;
        if (isThisFlowRunning)
        {
            label = flow == TaskFlowKind.RewardClaim ? "停止运行" : "停止运行";
            style = _panelStopButtonStyle!;
        }
        else if (isBlockedByOtherFlow)
        {
            label = flow == TaskFlowKind.RewardClaim
                ? "开始领奖励 (清日常运行中)"
                : "开始清日常 (领奖励运行中)";
            style = _panelDisabledButtonStyle!;
        }
        else
        {
            label = flow == TaskFlowKind.RewardClaim ? "开始运行" : "开始运行";
            style = flow == TaskFlowKind.RewardClaim ? _panelRewardButtonStyle! : _panelPrimaryButtonStyle!;
        }

        bool prevEnabled = GUI.enabled;
        GUI.enabled = !isBlockedByOtherFlow;
        bool clicked = GUI.Button(new Rect(x, y, width, height), new GUIContent(label), style);
        GUI.enabled = prevEnabled;

        if (clicked && !isBlockedByOtherFlow)
        {
            HandleFlowButtonClicked(flow);
        }
    }

    [HideFromIl2Cpp]
    private void DrawTaskToggle(float x, float y, float width, string title, ConfigEntry<bool> entry)
    {
        bool isChecked = entry.Value;
        var rowRect = new Rect(x, y, width, 25f);
        GUIStyle rowStyle = isChecked ? _toggleRowOnStyle! : _toggleRowOffStyle!;

        if (GUI.Button(rowRect, GUIContent.none, rowStyle))
        {
            isChecked = !isChecked;
            entry.Value = isChecked;
        }

        const float boxSize = 16f;
        var checkRect = new Rect(x + 8f, y + (rowRect.height - boxSize) * 0.5f, boxSize, boxSize);
        Texture2D checkTex = isChecked ? _checkboxCheckedTexture! : _checkboxUncheckedTexture!;
        GUI.DrawTexture(checkRect, checkTex);

        var labelRect = new Rect(x + 32f, y, width - 40f, rowRect.height);
        GUIStyle labelStyle = isChecked ? _toggleTextOnStyle! : _toggleTextOffStyle!;
        GUI.Label(labelRect, new GUIContent(title), labelStyle);
    }

    [HideFromIl2Cpp]
    private string BuildSummaryDisplay()
    {
        if (_coordinator.SummaryNotes.Count == 0)
        {
            return string.Empty;
        }

        int start = Math.Max(0, _coordinator.SummaryNotes.Count - 3);
        string result = "记录:";
        for (int i = start; i < _coordinator.SummaryNotes.Count; i++)
        {
            result += "\n- " + _coordinator.SummaryNotes[i];
        }

        return result;
    }

    [HideFromIl2Cpp]
    private void HandleFlowButtonClicked(TaskFlowKind flow)
    {
        string flowName = DailyRoutineCoordinator.FormatFlowName(flow);

        if (_coordinator.Status == AutomationRunStatus.Running)
        {
            if (_coordinator.CurrentFlow == flow)
            {
                _coordinator.Stop("已手动停止");
                _activityTracker.Observe(_coordinator);
                Plugin.Log.LogInfo($"[Automation] {flowName} stopped by user.");
                ShowToast($"已停止{flowName}", false);
            }
            else
            {
                string activeName = _coordinator.CurrentFlow.HasValue
                    ? DailyRoutineCoordinator.FormatFlowName(_coordinator.CurrentFlow.Value)
                    : "其他任务流";
                ShowToast($"{activeName}运行中，已阻塞{flowName}", false);
            }

            return;
        }

        var options = BuildRunOptionsFromConfig();
        _globalPopupGuard.ResetPauseLatch();

        if (!_coordinator.TryStart(flow, options))
        {
            ShowToast("当前有任务流正在运行，无法启动", false);
            return;
        }

        _automationRunSeq++;
        _activityTracker.OnFlowStarted(_coordinator);

        Plugin.Log.LogInfo($"[Automation] Flow {flow} started: Status={_coordinator.Status}, Msg={_coordinator.StatusMessage}");

        if (_coordinator.Status == AutomationRunStatus.Completed)
        {
            ShowToast(_coordinator.StatusMessage, false);
        }
        else
        {
            ShowToast(flow == TaskFlowKind.RewardClaim ? "开始一键领奖励" : "开始自动做日常", true);
        }
    }

    [HideFromIl2Cpp]
    private void HandleDailyResumeClicked()
    {
        if (_coordinator.Status == AutomationRunStatus.Running)
        {
            ShowToast("当前有任务流正在运行，无法继续断点", false);
            return;
        }

        DailyRoutineCheckpoint? checkpoint = _coordinator.DailyCheckpoint;
        if (checkpoint == null)
        {
            ShowToast("当前没有可继续的日常断点", false);
            return;
        }

        int prevNotes = checkpoint.SummaryNotes.Count;
        _globalPopupGuard.ResetPauseLatch();
        if (!_coordinator.TryResumeDailyRoutine(BuildRunOptionsFromConfig()))
        {
            ShowToast("无法从断点继续日常", false);
            return;
        }

        _automationRunSeq++;
        _activityTracker.OnFlowResumed(_coordinator, prevNotes);

        Plugin.Log.LogInfo($"[Automation] DailyRoutine resumed from checkpoint: Status={_coordinator.Status}, Msg={_coordinator.StatusMessage}");
        ShowToast(_coordinator.Status == AutomationRunStatus.Completed ? _coordinator.StatusMessage : "从断点继续日常", _coordinator.Status != AutomationRunStatus.Completed);
    }

    [HideFromIl2Cpp]
    private void HandleDailyDiscardClicked()
    {
        if (_coordinator.Status == AutomationRunStatus.Running)
        {
            ShowToast("当前有任务流正在运行，无法放弃断点", false);
            return;
        }

        if (!_coordinator.DiscardDailyCheckpoint("已手动放弃日常断点"))
        {
            ShowToast("当前没有可放弃的日常断点", false);
            return;
        }

        _activityTracker.RecordCheckpointDiscarded(_coordinator, "已手动放弃日常断点");
        Plugin.Log.LogInfo("[Automation] DailyRoutine checkpoint discarded by user.");
        ShowToast("已放弃日常断点", false);
    }

    [HideFromIl2Cpp]
    private void OnRoutineFinished(AutomationRunStatus finalStatus)
    {
        string notes = string.Join(" | ", _coordinator.SummaryNotes);
        string flowName = _coordinator.LastFlow.HasValue
            ? DailyRoutineCoordinator.FormatFlowName(_coordinator.LastFlow.Value)
            : "自动化任务";

        if (finalStatus == AutomationRunStatus.Completed)
        {
            Plugin.Log.LogInfo($"[Automation] {flowName} completed: {_coordinator.StatusMessage}. Notes: {notes}");
            ShowToast($"{flowName}已完成", true);
        }
        else if (finalStatus == AutomationRunStatus.Halted)
        {
            Plugin.Log.LogWarning($"[Automation] {flowName} halted: {_coordinator.StatusMessage}. Notes: {notes}");
            ShowToast($"已安全暂停: {_coordinator.StatusMessage}", false);
        }
    }

    [HideFromIl2Cpp]
    private void DrawToast()
    {
        InitToastStyles();

        float width = 440f;
        float height = 46f;
        float x = (Screen.width - width) / 2f;
        float y = 40f;

        GUI.Box(new Rect(x, y, width, height), GUIContent.none, _toastBoxStyle!);

        Color originalColor = GUI.color;
        GUI.color = _toastStatus ? new Color(0.46f, 0.98f, 0.46f, 1f) : new Color(1f, 0.72f, 0.3f, 1f);

        string label = $"[{MyPluginInfo.PLUGIN_NAME}] {_toastText}";
        GUI.Label(new Rect(x, y, width, height), new GUIContent(label), _toastTextStyle!);

        GUI.color = originalColor;
    }

    [HideFromIl2Cpp]
    private void ShowToast(string message, bool status)
    {
        _toastText = message;
        _toastStatus = status;
        _toastTimer = 2.5f;
    }

    [HideFromIl2Cpp]
    private void InitToastStyles()
    {
        if (_toastBoxStyle == null)
        {
            _toastBoxStyle = new GUIStyle
            {
                normal = { background = TrackSolidTexture(new Color(0.08f, 0.08f, 0.08f, 0.85f)) }
            };
        }

        if (_toastTextStyle == null)
        {
            _toastTextStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                wordWrap = true,
                normal = { textColor = Color.white }
            };
        }
    }

    [HideFromIl2Cpp]
    private void InitPanelStyles()
    {
        if (_panelBorderStyle == null)
        {
            _panelBorderStyle = new GUIStyle
            {
                normal = { background = TrackSolidTexture(new Color(0.28f, 0.35f, 0.45f, 0.92f)) }
            };
        }

        if (_panelBoxStyle == null)
        {
            _panelBoxStyle = new GUIStyle
            {
                normal = { background = TrackSolidTexture(new Color(0.07f, 0.09f, 0.12f, 0.92f)) }
            };
        }

        _dividerTexture ??= TrackSolidTexture(new Color(1f, 1f, 1f, 0.10f));

        if (_panelHeaderStyle == null)
        {
            _panelHeaderStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.93f, 0.96f, 1f, 1f) }
            };
        }

        if (_sectionHeaderStyle == null)
        {
            _sectionHeaderStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.64f, 0.74f, 0.86f, 1f) }
            };
        }

        if (_panelTextStyle == null)
        {
            _panelTextStyle = new GUIStyle
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = 12,
                wordWrap = true,
                normal = { textColor = new Color(0.84f, 0.88f, 0.92f, 1f) }
            };
        }

        _collapseButtonStyle ??= CreateButtonStyle(
            normalBg: new Color(0.18f, 0.22f, 0.28f, 0.92f),
            hoverBg: new Color(0.24f, 0.30f, 0.38f, 0.98f),
            activeBg: new Color(0.14f, 0.17f, 0.22f, 1f),
            normalText: new Color(0.90f, 0.94f, 0.98f, 1f),
            hoverText: Color.white,
            activeText: new Color(0.82f, 0.86f, 0.90f, 1f),
            fontSize: 12,
            fontStyle: FontStyle.Normal);

        if (_arrowExpandedTexture == null)
        {
            _arrowExpandedTexture = CreateArrowTexture(expanded: true);
            _ownedTextures.Add(_arrowExpandedTexture);
        }

        if (_arrowCollapsedTexture == null)
        {
            _arrowCollapsedTexture = CreateArrowTexture(expanded: false);
            _ownedTextures.Add(_arrowCollapsedTexture);
        }

        if (_toggleRowOffStyle == null || _toggleRowOnStyle == null)
        {
            Texture2D rowActive = TrackSolidTexture(new Color(0.10f, 0.13f, 0.17f, 0.96f));
            _toggleRowOffStyle ??= new GUIStyle
            {
                normal = { background = TrackSolidTexture(new Color(0.13f, 0.16f, 0.21f, 0.72f)) },
                hover = { background = TrackSolidTexture(new Color(0.18f, 0.22f, 0.29f, 0.90f)) },
                active = { background = rowActive }
            };

            _toggleRowOnStyle ??= new GUIStyle
            {
                normal = { background = TrackSolidTexture(new Color(0.14f, 0.22f, 0.19f, 0.78f)) },
                hover = { background = TrackSolidTexture(new Color(0.18f, 0.29f, 0.24f, 0.92f)) },
                active = { background = rowActive }
            };
        }

        if (_checkboxUncheckedTexture == null)
        {
            _checkboxUncheckedTexture = CreateCheckboxTexture(isChecked: false);
            _ownedTextures.Add(_checkboxUncheckedTexture);
        }

        if (_checkboxCheckedTexture == null)
        {
            _checkboxCheckedTexture = CreateCheckboxTexture(isChecked: true);
            _ownedTextures.Add(_checkboxCheckedTexture);
        }

        _toggleTextOnStyle ??= new GUIStyle
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 13,
            normal = { textColor = new Color(0.95f, 0.98f, 1f, 1f) }
        };

        _toggleTextOffStyle ??= new GUIStyle
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 13,
            normal = { textColor = new Color(0.58f, 0.64f, 0.72f, 1f) }
        };

        _panelPrimaryButtonStyle ??= CreateButtonStyle(
            normalBg: new Color(0.16f, 0.48f, 0.28f, 0.95f),
            hoverBg: new Color(0.20f, 0.57f, 0.34f, 0.98f),
            activeBg: new Color(0.13f, 0.39f, 0.22f, 1f),
            normalText: Color.white,
            hoverText: Color.white,
            activeText: new Color(0.88f, 0.94f, 0.90f, 1f),
            fontSize: 13,
            fontStyle: FontStyle.Bold);

        _panelRewardButtonStyle ??= CreateButtonStyle(
            normalBg: new Color(0.17f, 0.40f, 0.66f, 0.95f),
            hoverBg: new Color(0.22f, 0.49f, 0.78f, 0.98f),
            activeBg: new Color(0.13f, 0.32f, 0.54f, 1f),
            normalText: Color.white,
            hoverText: Color.white,
            activeText: new Color(0.88f, 0.93f, 0.98f, 1f),
            fontSize: 13,
            fontStyle: FontStyle.Bold);

        _panelStopButtonStyle ??= CreateButtonStyle(
            normalBg: new Color(0.62f, 0.20f, 0.20f, 0.95f),
            hoverBg: new Color(0.72f, 0.24f, 0.24f, 0.98f),
            activeBg: new Color(0.50f, 0.16f, 0.16f, 1f),
            normalText: Color.white,
            hoverText: Color.white,
            activeText: new Color(0.95f, 0.88f, 0.88f, 1f),
            fontSize: 13,
            fontStyle: FontStyle.Bold);

        _panelDisabledButtonStyle ??= CreateButtonStyle(
            normalBg: new Color(0.14f, 0.17f, 0.21f, 0.72f),
            hoverBg: new Color(0.14f, 0.17f, 0.21f, 0.72f),
            activeBg: new Color(0.14f, 0.17f, 0.21f, 0.72f),
            normalText: new Color(0.50f, 0.56f, 0.63f, 1f),
            hoverText: new Color(0.50f, 0.56f, 0.63f, 1f),
            activeText: new Color(0.50f, 0.56f, 0.63f, 1f),
            fontSize: 12,
            fontStyle: FontStyle.Normal);
    }

    [HideFromIl2Cpp]
    private GUIStyle CreateButtonStyle(
        Color normalBg,
        Color hoverBg,
        Color activeBg,
        Color normalText,
        Color hoverText,
        Color activeText,
        int fontSize,
        FontStyle fontStyle) => new()
    {
        alignment = TextAnchor.MiddleCenter,
        fontSize = fontSize,
        fontStyle = fontStyle,
        normal = { background = TrackSolidTexture(normalBg), textColor = normalText },
        hover = { background = TrackSolidTexture(hoverBg), textColor = hoverText },
        active = { background = TrackSolidTexture(activeBg), textColor = activeText }
    };

    [HideFromIl2Cpp]
    private Texture2D TrackSolidTexture(Color color)
    {
        Texture2D tex = CreateSolidTexture(color);
        _ownedTextures.Add(tex);
        return tex;
    }

    [HideFromIl2Cpp]
    private static Texture2D CreateArrowTexture(bool expanded)
    {
        const int size = 13;
        var tex = new Texture2D(size, size)
        {
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        var transparent = new Color(0f, 0f, 0f, 0f);
        var arrowColor = new Color(0.90f, 0.94f, 0.98f, 1f);

        for (int py = 0; py < size; py++)
        {
            for (int px = 0; px < size; px++)
            {
                bool filled = expanded
                    ? py >= 4 && py <= 8 && px >= 2 + (8 - py) && px <= 10 - (8 - py)
                    : px >= 4 && px <= 8 && py >= 2 + (px - 4) && py <= 10 - (px - 4);
                tex.SetPixel(px, py, filled ? arrowColor : transparent);
            }
        }

        tex.Apply();
        return tex;
    }

    [HideFromIl2Cpp]
    private static Texture2D CreateCheckboxTexture(bool isChecked)
    {
        const int size = 16;
        var tex = new Texture2D(size, size)
        {
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        var transparent = new Color(0f, 0f, 0f, 0f);
        var borderColor = isChecked
            ? new Color(0.29f, 0.78f, 0.50f, 1f)
            : new Color(0.44f, 0.52f, 0.64f, 1f);
        var fillColor = isChecked
            ? new Color(0.18f, 0.58f, 0.35f, 1f)
            : new Color(0.09f, 0.11f, 0.15f, 0.96f);

        for (int py = 0; py < size; py++)
        {
            for (int px = 0; px < size; px++)
            {
                bool isOuterCorner =
                    (px == 0 || px == size - 1) &&
                    (py == 0 || py == size - 1);

                if (isOuterCorner)
                {
                    tex.SetPixel(px, py, transparent);
                    continue;
                }

                bool isBorder =
                    px == 0 || px == size - 1 ||
                    py == 0 || py == size - 1 ||
                    ((px == 1 || px == size - 2) && (py == 1 || py == size - 2));

                tex.SetPixel(px, py, isBorder ? borderColor : fillColor);
            }
        }

        if (isChecked)
        {
            int[] checkX = { 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12 };
            int[] checkY = { 8, 7, 7, 6, 6, 5, 5, 4, 6, 5, 7, 6, 8, 7,  9,  8, 10,  9, 11, 10 };
            for (int i = 0; i < checkX.Length; i++)
            {
                tex.SetPixel(checkX[i], checkY[i], Color.white);
            }
        }

        tex.Apply();
        return tex;
    }

    [HideFromIl2Cpp]
    private static Texture2D CreateSolidTexture(Color color)
    {
        var tex = new Texture2D(1, 1)
        {
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp
        };
        tex.SetPixel(0, 0, color);
        tex.Apply();
        return tex;
    }

    [HideFromIl2Cpp]
    private static RunOptions BuildRunOptionsFromConfig() => new(
        RunIdleRewards: PluginConfig.EnableIdleRewards.Value,
        RunHomeGifts: PluginConfig.EnableHomeGifts.Value,
        RunFreeGems: PluginConfig.EnableFreeGems.Value,
        RunUnionRequest: PluginConfig.EnableUnionRequest.Value,
        RunDisaster: PluginConfig.EnableDisaster.Value,
        RunEncounterQuest: PluginConfig.EnableEncounterQuest.Value,
        RunMission: PluginConfig.EnableMission.Value,
        RunPresentBox: PluginConfig.EnablePresentBox.Value,
        ActionCooldownSeconds: Mathf.Max(0.55f, PluginConfig.ActionCooldownSeconds.Value),
        StepTimeoutSeconds: Mathf.Max(5f, PluginConfig.StepTimeoutSeconds.Value),
        BattleTimeoutSeconds: Mathf.Max(30f, PluginConfig.BattleTimeoutSeconds.Value));

    [HideFromIl2Cpp]
    public static AutomationTasksConfigDto BuildTasksConfigSnapshot() => new()
    {
        HomeGifts = PluginConfig.EnableHomeGifts.Value,
        IdleRewards = PluginConfig.EnableIdleRewards.Value,
        FreeGems = PluginConfig.EnableFreeGems.Value,
        UnionRequest = PluginConfig.EnableUnionRequest.Value,
        EncounterQuest = PluginConfig.EnableEncounterQuest.Value,
        Disaster = PluginConfig.EnableDisaster.Value,
        Mission = PluginConfig.EnableMission.Value,
        PresentBox = PluginConfig.EnablePresentBox.Value
    };

    [HideFromIl2Cpp]
    public static AutomationStatusDto GetAutomationStatusSnapshot()
    {
        Behaviour? inst = _instance;
        if (inst == null)
        {
            return new AutomationStatusDto
            {
                Status = AutomationRunStatus.Idle.ToString(),
                AutoDismissPopupsEnabled = PluginConfig.EnableAutoDismissPopups.Value,
                Tasks = BuildTasksConfigSnapshot()
            };
        }

        var completed = new List<string>(inst._coordinator.CompletedTasks.Count);
        for (int i = 0; i < inst._coordinator.CompletedTasks.Count; i++)
        {
            completed.Add(inst._coordinator.CompletedTasks[i].ToString());
        }

        var notes = new List<string>(inst._coordinator.SummaryNotes.Count);
        for (int i = 0; i < inst._coordinator.SummaryNotes.Count; i++)
        {
            notes.Add(inst._coordinator.SummaryNotes[i]);
        }

        return new AutomationStatusDto
        {
            Status = inst._coordinator.Status.ToString(),
            CurrentFlow = inst._coordinator.CurrentFlow?.ToString(),
            LastFlow = inst._coordinator.LastFlow?.ToString(),
            CurrentTask = inst._coordinator.CurrentTask?.ToString(),
            StatusMessage = inst._coordinator.StatusMessage,
            RunSeq = inst._automationRunSeq,
            HasDailyCheckpoint = inst._coordinator.HasDailyCheckpoint,
            DailyCheckpoint = BuildCheckpointDto(inst._coordinator.DailyCheckpoint),
            AutoDismissPopupsEnabled = PluginConfig.EnableAutoDismissPopups.Value,
            AutoDismissStatusMessage = inst._globalPopupGuard.StatusMessage,
            AutoDismissCount = inst._globalPopupGuard.TotalHandledCount,
            Tasks = BuildTasksConfigSnapshot(),
            CompletedTasks = completed,
            SummaryNotes = notes,
            RecentActivities = inst._activityTracker.Log.GetRecent(50)
        };
    }

    [HideFromIl2Cpp]
    private static AutomationCheckpointDto? BuildCheckpointDto(DailyRoutineCheckpoint? checkpoint)
    {
        if (checkpoint == null)
        {
            return null;
        }

        var remaining = new List<string>(checkpoint.RemainingTasks.Count);
        for (int i = 0; i < checkpoint.RemainingTasks.Count; i++)
        {
            remaining.Add(checkpoint.RemainingTasks[i].ToString());
        }

        var completed = new List<string>(checkpoint.CompletedTasks.Count);
        for (int i = 0; i < checkpoint.CompletedTasks.Count; i++)
        {
            completed.Add(checkpoint.CompletedTasks[i].ToString());
        }

        var notes = new List<string>(checkpoint.SummaryNotes.Count);
        for (int i = 0; i < checkpoint.SummaryNotes.Count; i++)
        {
            notes.Add(checkpoint.SummaryNotes[i]);
        }

        return new AutomationCheckpointDto
        {
            Flow = checkpoint.Flow.ToString(),
            CurrentTask = checkpoint.CurrentTask?.ToString(),
            ReturningHomeAtEnd = checkpoint.ReturningHomeAtEnd,
            RemainingTasks = remaining,
            CompletedTasks = completed,
            SummaryNotes = notes,
            InterruptedStatus = checkpoint.InterruptedStatus.ToString(),
            Reason = checkpoint.Reason,
            InterruptedAtUtc = checkpoint.InterruptedAtUtc
        };
    }

    [HideFromIl2Cpp]
    public static AutomationStatusDto UpdateAutomationSettings(UpdateAutomationSettingsRequest patch)
    {
        if (patch != null)
        {
            if (patch.HomeGifts.HasValue) PluginConfig.EnableHomeGifts.Value = patch.HomeGifts.Value;
            if (patch.IdleRewards.HasValue) PluginConfig.EnableIdleRewards.Value = patch.IdleRewards.Value;
            if (patch.FreeGems.HasValue) PluginConfig.EnableFreeGems.Value = patch.FreeGems.Value;
            if (patch.UnionRequest.HasValue) PluginConfig.EnableUnionRequest.Value = patch.UnionRequest.Value;
            if (patch.EncounterQuest.HasValue) PluginConfig.EnableEncounterQuest.Value = patch.EncounterQuest.Value;
            if (patch.Disaster.HasValue) PluginConfig.EnableDisaster.Value = patch.Disaster.Value;
            if (patch.Mission.HasValue) PluginConfig.EnableMission.Value = patch.Mission.Value;
            if (patch.PresentBox.HasValue) PluginConfig.EnablePresentBox.Value = patch.PresentBox.Value;
            if (patch.AutoDismissPopups.HasValue) PluginConfig.EnableAutoDismissPopups.Value = patch.AutoDismissPopups.Value;
        }

        return GetAutomationStatusSnapshot();
    }

    [HideFromIl2Cpp]
    public static AutomationStartOutcome StartAutomationFlowFromApi(TaskFlowKind flow)
    {
        Behaviour? inst = _instance;
        if (inst == null)
        {
            return new AutomationStartOutcome(AutomationStartResultKind.NotReady, GetAutomationStatusSnapshot());
        }

        if (inst._coordinator.Status == AutomationRunStatus.Running || EventClearingRuntimeHost.IsRunning)
        {
            return new AutomationStartOutcome(AutomationStartResultKind.AlreadyRunning, GetAutomationStatusSnapshot());
        }

        inst._globalPopupGuard.ResetPauseLatch();
        if (!inst._coordinator.TryStart(flow, BuildRunOptionsFromConfig()))
        {
            return new AutomationStartOutcome(AutomationStartResultKind.AlreadyRunning, GetAutomationStatusSnapshot());
        }

        inst._automationRunSeq++;
        inst._activityTracker.OnFlowStarted(inst._coordinator);
        Plugin.Log.LogInfo($"[Automation] Flow {flow} started via API: Status={inst._coordinator.Status}, Msg={inst._coordinator.StatusMessage}");
        return new AutomationStartOutcome(AutomationStartResultKind.Started, GetAutomationStatusSnapshot());
    }

    [HideFromIl2Cpp]
    public static AutomationResumeOutcome ResumeDailyRoutineFromApi()
    {
        Behaviour? inst = _instance;
        if (inst == null)
        {
            return new AutomationResumeOutcome(AutomationResumeResultKind.NotReady, GetAutomationStatusSnapshot());
        }

        if (inst._coordinator.Status == AutomationRunStatus.Running || EventClearingRuntimeHost.IsRunning)
        {
            return new AutomationResumeOutcome(AutomationResumeResultKind.AlreadyRunning, GetAutomationStatusSnapshot());
        }

        DailyRoutineCheckpoint? checkpoint = inst._coordinator.DailyCheckpoint;
        if (checkpoint == null)
        {
            return new AutomationResumeOutcome(AutomationResumeResultKind.NoCheckpoint, GetAutomationStatusSnapshot());
        }

        int prevNotes = checkpoint.SummaryNotes.Count;
        inst._globalPopupGuard.ResetPauseLatch();
        if (!inst._coordinator.TryResumeDailyRoutine(BuildRunOptionsFromConfig()))
        {
            return new AutomationResumeOutcome(AutomationResumeResultKind.NoCheckpoint, GetAutomationStatusSnapshot());
        }

        inst._automationRunSeq++;
        inst._activityTracker.OnFlowResumed(inst._coordinator, prevNotes);
        Plugin.Log.LogInfo($"[Automation] DailyRoutine resumed via API: Status={inst._coordinator.Status}, Msg={inst._coordinator.StatusMessage}");
        return new AutomationResumeOutcome(AutomationResumeResultKind.Resumed, GetAutomationStatusSnapshot());
    }

    [HideFromIl2Cpp]
    public static AutomationDiscardOutcome DiscardDailyCheckpointFromApi(string? reason)
    {
        Behaviour? inst = _instance;
        if (inst == null)
        {
            return new AutomationDiscardOutcome(AutomationDiscardResultKind.NotReady, GetAutomationStatusSnapshot());
        }

        if (inst._coordinator.Status == AutomationRunStatus.Running)
        {
            return new AutomationDiscardOutcome(AutomationDiscardResultKind.AlreadyRunning, GetAutomationStatusSnapshot());
        }

        if (!inst._coordinator.HasDailyCheckpoint)
        {
            return new AutomationDiscardOutcome(AutomationDiscardResultKind.NoCheckpoint, GetAutomationStatusSnapshot());
        }

        string effectiveReason = string.IsNullOrWhiteSpace(reason) ? "通过 API 放弃日常断点" : reason.Trim();
        inst._coordinator.DiscardDailyCheckpoint(effectiveReason);
        inst._activityTracker.RecordCheckpointDiscarded(inst._coordinator, effectiveReason);
        Plugin.Log.LogInfo($"[Automation] DailyRoutine checkpoint discarded via API: {effectiveReason}");
        return new AutomationDiscardOutcome(AutomationDiscardResultKind.Discarded, GetAutomationStatusSnapshot());
    }

    [HideFromIl2Cpp]
    public static AutomationStatusDto StopAutomationFlowFromApi(string? reason)
    {
        Behaviour? inst = _instance;
        if (inst != null && inst._coordinator.Status == AutomationRunStatus.Running)
        {
            string stopReason = string.IsNullOrWhiteSpace(reason) ? "通过 API 手动停止" : reason.Trim();
            inst._coordinator.Stop(stopReason);
            inst._activityTracker.Observe(inst._coordinator);
            Plugin.Log.LogInfo($"[Automation] Flow stopped via API: {stopReason}");
        }

        return GetAutomationStatusSnapshot();
    }

    [HideFromIl2Cpp]
    private static string BuildAbyssSlStatusLine()
    {
        AbyssSlRuntimeHost.GetCounters(
            out _,
            out long kept,
            out long rerolled,
            out _,
            out long intercepted,
            out SlEvaluationResult? lastEval);

        string lastText = lastEval != null
            ? $"{lastEval.Decision} ({lastEval.Mode?.ToKey() ?? "-"})"
            : "暂无";
        string portText = LocalApiServer.Port > 0 ? $":{LocalApiServer.Port}" : "off";
        return $"状态: {AbyssSlRuntimeHost.State} | API {portText} | 保{kept}/重{rerolled}/拦{intercepted}\n最近: {lastText}";
    }

    [HideFromIl2Cpp]
    private static string FormatRunStatus(AutomationRunStatus status) => status switch
    {
        AutomationRunStatus.Idle => "待机",
        AutomationRunStatus.Running => "运行中",
        AutomationRunStatus.Completed => "已完成",
        AutomationRunStatus.Halted => "已暂停(熔断)",
        AutomationRunStatus.Stopped => "已停止",
        _ => status.ToString()
    };
}
