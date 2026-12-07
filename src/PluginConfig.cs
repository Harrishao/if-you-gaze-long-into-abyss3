using BepInEx.Configuration;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3;

public static class PluginConfig
{
    public static ConfigEntry<bool> EnableDebugDumpHotkey { get; private set; } = null!;
    public static ConfigEntry<KeyCode> DumpUiKey { get; private set; } = null!;
    public static ConfigEntry<KeyCode> TogglePanelKey { get; private set; } = null!;
    public static ConfigEntry<KeyCode> StartStopRoutineKey { get; private set; } = null!;

    public static ConfigEntry<bool> EnableIdleRewards { get; private set; } = null!;
    public static ConfigEntry<bool> EnableHomeGifts { get; private set; } = null!;
    public static ConfigEntry<bool> EnableUnionRequest { get; private set; } = null!;
    public static ConfigEntry<bool> EnableDisaster { get; private set; } = null!;

    public static ConfigEntry<float> ActionCooldownSeconds { get; private set; } = null!;
    public static ConfigEntry<float> StepTimeoutSeconds { get; private set; } = null!;
    public static ConfigEntry<float> BattleTimeoutSeconds { get; private set; } = null!;

    public static void Init(ConfigFile config)
    {
        EnableDebugDumpHotkey = config.Bind(
            "Debug",
            "EnableDebugDumpHotkey",
            true,
            "是否启用鼠标悬停UI信息Dump调试热键"
        );

        DumpUiKey = config.Bind(
            "Hotkeys",
            "DumpUiKey",
            KeyCode.Alpha2,
            "Dump当前鼠标悬停处UI层级与组件信息的热键（默认主键盘数字2）"
        );

        TogglePanelKey = config.Bind(
            "Hotkeys",
            "TogglePanelKey",
            KeyCode.F8,
            "显示/隐藏 MVP1 自动日常控制面板热键（默认 F8）"
        );

        StartStopRoutineKey = config.Bind(
            "Hotkeys",
            "StartStopRoutineKey",
            KeyCode.F9,
            "一键启动/停止 MVP1 自动清日常热键（默认 F9）"
        );

        EnableIdleRewards = config.Bind(
            "Automation",
            "EnableIdleRewards",
            true,
            "MVP1: 是否自动领取挂机收益"
        );

        EnableHomeGifts = config.Bind(
            "Automation",
            "EnableHomeGifts",
            true,
            "MVP1: 是否自动领取主页小人日常礼物（自动避让带EVENT剧情小人）"
        );

        EnableUnionRequest = config.Bind(
            "Automation",
            "EnableUnionRequest",
            true,
            "MVP1: 是否自动扫荡每日开放势力塔"
        );

        EnableDisaster = config.Bind(
            "Automation",
            "EnableDisaster",
            true,
            "MVP1: 是否自动清理每日灾厄（首打自动战斗解锁扫荡，严格避让大灾厄）"
        );

        ActionCooldownSeconds = config.Bind(
            "Automation",
            "ActionCooldownSeconds",
            0.65f,
            "两次自动化点击之间的最小安全冷却秒数（需 >= 0.55s 以避开 AppButton 500ms 节流）"
        );

        StepTimeoutSeconds = config.Bind(
            "Automation",
            "StepTimeoutSeconds",
            20f,
            "普通界面单步状态无变化超时阈值（秒）"
        );

        BattleTimeoutSeconds = config.Bind(
            "Automation",
            "BattleTimeoutSeconds",
            360f,
            "灾厄首打战斗等待超时阈值（秒）"
        );
    }
}
