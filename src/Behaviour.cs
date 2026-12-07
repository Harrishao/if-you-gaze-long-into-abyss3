using System;
using BepInEx.Configuration;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.Diagnostics;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3;

public class Behaviour : MonoBehaviour
{
    private readonly DailyRoutineCoordinator _coordinator = new();

    private bool _isPanelVisible = true;
    private float _toastTimer;
    private string _toastText = string.Empty;
    private bool _toastStatus;

    private GUIStyle? _toastBoxStyle;
    private GUIStyle? _toastTextStyle;
    private GUIStyle? _panelBoxStyle;
    private GUIStyle? _panelHeaderStyle;
    private GUIStyle? _panelTextStyle;
    private GUIStyle? _panelButtonStyle;
    private GUIStyle? _panelPrimaryButtonStyle;
    private GUIStyle? _panelStopButtonStyle;

    private Texture2D? _toastBgTexture;
    private Texture2D? _panelBgTexture;
    private Texture2D? _btnBgTexture;
    private Texture2D? _primaryBtnBgTexture;
    private Texture2D? _stopBtnBgTexture;

    // IL2CPP 构造函数
    public Behaviour(IntPtr ptr) : base(ptr)
    {
    }

    private void Awake()
    {
        Plugin.Log.LogInfo("Behaviour initialized.");
    }

    private void OnDestroy()
    {
        DestroyTexture(ref _toastBgTexture);
        DestroyTexture(ref _panelBgTexture);
        DestroyTexture(ref _btnBgTexture);
        DestroyTexture(ref _primaryBtnBgTexture);
        DestroyTexture(ref _stopBtnBgTexture);

        _toastBoxStyle = null;
        _toastTextStyle = null;
        _panelBoxStyle = null;
        _panelHeaderStyle = null;
        _panelTextStyle = null;
        _panelButtonStyle = null;
        _panelPrimaryButtonStyle = null;
        _panelStopButtonStyle = null;
    }

    private void Update()
    {
        float unscaledDt = Time.unscaledDeltaTime;

        if (_toastTimer > 0f)
        {
            // Use unscaledDeltaTime so the HUD stays responsive even if another plugin freezes Time.timeScale.
            _toastTimer -= unscaledDt;
        }

        if (PluginConfig.EnableDebugDumpHotkey.Value && Input.GetKeyDown(PluginConfig.DumpUiKey.Value))
        {
            var (success, toastMessage) = UiHoverDumper.CaptureAndDump();
            ShowToast(toastMessage, success);
        }

        if (Input.GetKeyDown(PluginConfig.TogglePanelKey.Value))
        {
            _isPanelVisible = !_isPanelVisible;
        }

        if (Input.GetKeyDown(PluginConfig.StartStopRoutineKey.Value))
        {
            ToggleRoutineExecution();
        }

        if (_coordinator.Status == AutomationRunStatus.Running)
        {
            AutomationRunStatus prevStatus = _coordinator.Status;
            GameScreenState screenState = GameStateObserver.Observe();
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
        }
    }

    private void OnGUI()
    {
        if (_isPanelVisible)
        {
            DrawControlPanel();
        }

        if (_toastTimer > 0f)
        {
            DrawToast();
        }
    }

    [HideFromIl2Cpp]
    private void DrawControlPanel()
    {
        InitPanelStyles();

        const float panelX = 16f;
        const float panelY = 16f;
        const float panelW = 310f;
        const float pad = 12f;
        const float innerW = panelW - pad * 2f;

        string summaryText = BuildSummaryDisplay();
        float summaryHeight = string.IsNullOrEmpty(summaryText) ? 0f : 66f;
        float panelH = 316f + summaryHeight;

        GUI.Box(new Rect(panelX, panelY, panelW, panelH), GUIContent.none, _panelBoxStyle!);

        float x = panelX + pad;
        float y = panelY + 10f;

        GUI.Label(
            new Rect(x, y, innerW - 64f, 24f),
            new GUIContent("当你凝视深渊时..."),
            _panelHeaderStyle!);

        if (GUI.Button(new Rect(x + innerW - 60f, y, 60f, 22f), new GUIContent("隐藏 F8"), _panelButtonStyle!))
        {
            _isPanelVisible = false;
        }

        y += 30f;

        DrawTaskToggle(x, y, innerW, "挂机箱", PluginConfig.EnableIdleRewards);
        y += 28f;
        DrawTaskToggle(x, y, innerW, "送礼小人", PluginConfig.EnableHomeGifts);
        y += 28f;
        DrawTaskToggle(x, y, innerW, "势力塔", PluginConfig.EnableUnionRequest);
        y += 28f;
        DrawTaskToggle(x, y, innerW, "灾厄", PluginConfig.EnableDisaster);
        y += 34f;

        bool isRunning = _coordinator.Status == AutomationRunStatus.Running;
        string primaryLabel = isRunning ? "停止运行 (F9)" : "开始清日常 (F9)";
        GUIStyle primaryStyle = isRunning ? _panelStopButtonStyle! : _panelPrimaryButtonStyle!;

        if (GUI.Button(new Rect(x, y, innerW, 32f), new GUIContent(primaryLabel), primaryStyle))
        {
            ToggleRoutineExecution();
        }

        y += 40f;

        string taskLabel = _coordinator.CurrentTask.HasValue
            ? DailyRoutineCoordinator.FormatTaskName(_coordinator.CurrentTask.Value)
            : "-";

        string statusBlock =
            $"状态: {FormatRunStatus(_coordinator.Status)} | 当前: {taskLabel}\n" +
            $"说明: {_coordinator.StatusMessage}";

        GUI.Label(new Rect(x, y, innerW, 72f), new GUIContent(statusBlock), _panelTextStyle!);

        if (summaryHeight > 0f)
        {
            y += 74f;
            GUI.Label(new Rect(x, y, innerW, summaryHeight), new GUIContent(summaryText), _panelTextStyle!);
        }
    }

    [HideFromIl2Cpp]
    private void DrawTaskToggle(float x, float y, float width, string title, ConfigEntry<bool> entry)
    {
        string prefix = entry.Value ? "[x] " : "[ ] ";
        if (GUI.Button(new Rect(x, y, width, 24f), new GUIContent(prefix + title), _panelButtonStyle!))
        {
            entry.Value = !entry.Value;
        }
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
    private void ToggleRoutineExecution()
    {
        if (_coordinator.Status == AutomationRunStatus.Running)
        {
            _coordinator.Stop("已手动停止 (F9)");
            Plugin.Log.LogInfo("[Automation] Routine stopped by user.");
            ShowToast("已停止自动清日常", false);
            return;
        }

        var options = new Mvp1RunOptions(
            RunIdleRewards: PluginConfig.EnableIdleRewards.Value,
            RunHomeGifts: PluginConfig.EnableHomeGifts.Value,
            RunUnionRequest: PluginConfig.EnableUnionRequest.Value,
            RunDisaster: PluginConfig.EnableDisaster.Value,
            ActionCooldownSeconds: Mathf.Max(0.55f, PluginConfig.ActionCooldownSeconds.Value),
            StepTimeoutSeconds: Mathf.Max(5f, PluginConfig.StepTimeoutSeconds.Value),
            BattleTimeoutSeconds: Mathf.Max(30f, PluginConfig.BattleTimeoutSeconds.Value));

        _coordinator.Start(options);
        Plugin.Log.LogInfo($"[Automation] Routine started: Status={_coordinator.Status}, Msg={_coordinator.StatusMessage}");

        if (_coordinator.Status == AutomationRunStatus.Completed)
        {
            ShowToast(_coordinator.StatusMessage, false);
        }
        else
        {
            ShowToast("开始执行 MVP1 自动清日常", true);
        }
    }

    [HideFromIl2Cpp]
    private void OnRoutineFinished(AutomationRunStatus finalStatus)
    {
        string notes = string.Join(" | ", _coordinator.SummaryNotes);
        if (finalStatus == AutomationRunStatus.Completed)
        {
            Plugin.Log.LogInfo($"[Automation] Completed: {_coordinator.StatusMessage}. Notes: {notes}");
            ShowToast("MVP1 自动清日常已完成", true);
        }
        else if (finalStatus == AutomationRunStatus.Halted)
        {
            Plugin.Log.LogWarning($"[Automation] Halted: {_coordinator.StatusMessage}. Notes: {notes}");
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
            _toastBgTexture = CreateSolidTexture(new Color(0.08f, 0.08f, 0.08f, 0.85f));
            _toastBoxStyle = new GUIStyle
            {
                normal = { background = _toastBgTexture }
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
        if (_panelBoxStyle == null)
        {
            _panelBgTexture = CreateSolidTexture(new Color(0.07f, 0.09f, 0.12f, 0.88f));
            _panelBoxStyle = new GUIStyle
            {
                normal = { background = _panelBgTexture }
            };
        }

        if (_panelHeaderStyle == null)
        {
            _panelHeaderStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.92f, 0.96f, 1f, 1f) }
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

        if (_panelButtonStyle == null)
        {
            _btnBgTexture = CreateSolidTexture(new Color(0.18f, 0.22f, 0.28f, 0.95f));
            _panelButtonStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleLeft,
                fontSize = 12,
                padding = new RectOffset(8, 8, 2, 2),
                normal = { background = _btnBgTexture, textColor = Color.white }
            };
        }

        if (_panelPrimaryButtonStyle == null)
        {
            _primaryBtnBgTexture = CreateSolidTexture(new Color(0.16f, 0.48f, 0.28f, 0.95f));
            _panelPrimaryButtonStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { background = _primaryBtnBgTexture, textColor = Color.white }
            };
        }

        if (_panelStopButtonStyle == null)
        {
            _stopBtnBgTexture = CreateSolidTexture(new Color(0.62f, 0.20f, 0.20f, 0.95f));
            _panelStopButtonStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                normal = { background = _stopBtnBgTexture, textColor = Color.white }
            };
        }
    }

    [HideFromIl2Cpp]
    private static Texture2D CreateSolidTexture(Color color)
    {
        var tex = new Texture2D(1, 1)
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        tex.SetPixel(0, 0, color);
        tex.Apply();
        return tex;
    }

    [HideFromIl2Cpp]
    private static void DestroyTexture(ref Texture2D? tex)
    {
        if (tex != null)
        {
            Destroy(tex);
            tex = null;
        }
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
