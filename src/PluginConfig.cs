using BepInEx.Configuration;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3;

public static class PluginConfig
{
    public static ConfigEntry<bool> EnableDebugDumpHotkey { get; private set; } = null!;
    public static ConfigEntry<KeyCode> DumpUiKey { get; private set; } = null!;
    public static ConfigEntry<KeyCode> TogglePanelKey { get; private set; } = null!;
    public static ConfigEntry<KeyCode> ToggleConsoleKey { get; private set; } = null!;

    public static ConfigEntry<bool> EnableIdleRewards { get; private set; } = null!;
    public static ConfigEntry<bool> EnableHomeGifts { get; private set; } = null!;
    public static ConfigEntry<bool> EnableFreeGems { get; private set; } = null!;
    public static ConfigEntry<bool> EnableUnionRequest { get; private set; } = null!;
    public static ConfigEntry<bool> EnableDisaster { get; private set; } = null!;
    public static ConfigEntry<bool> EnableEncounterQuest { get; private set; } = null!;
    public static ConfigEntry<bool> EnableMission { get; private set; } = null!;
    public static ConfigEntry<bool> EnablePresentBox { get; private set; } = null!;
    public static ConfigEntry<bool> EnableAutoDismissPopups { get; private set; } = null!;
    public static ConfigEntry<bool> EventClearingSkipStory { get; private set; } = null!;

    public static ConfigEntry<float> ActionCooldownSeconds { get; private set; } = null!;
    public static ConfigEntry<float> StepTimeoutSeconds { get; private set; } = null!;
    public static ConfigEntry<float> BattleTimeoutSeconds { get; private set; } = null!;

    public static ConfigEntry<bool> EnableLootCapture { get; private set; } = null!;
    public static ConfigEntry<int> MaxCaptureHistory { get; private set; } = null!;
    public static ConfigEntry<bool> LogCaptureSummary { get; private set; } = null!;
    public static ConfigEntry<string> LootDataDirectory { get; private set; } = null!;
    public static ConfigEntry<bool> EnableLootStats { get; private set; } = null!;

    public static ConfigEntry<bool> EnableAbyssSl { get; private set; } = null!;
    public static ConfigEntry<bool> EnableAbyssDefeatProtection { get; private set; } = null!;
    public static ConfigEntry<float> ReturnReadyBufferSeconds { get; private set; } = null!;
    public static ConfigEntry<float> ReturnTimeoutSeconds { get; private set; } = null!;

    public static ConfigEntry<bool> EnableGeneralSl { get; private set; } = null!;
    public static ConfigEntry<float> GeneralSlReadyBufferSeconds { get; private set; } = null!;
    public static ConfigEntry<float> GeneralSlBattleTimeoutSeconds { get; private set; } = null!;
    public static ConfigEntry<float> GeneralSlRetrySettleSeconds { get; private set; } = null!;
    public static ConfigEntry<float> GeneralSlRetryTimeoutSeconds { get; private set; } = null!;

    public static ConfigEntry<bool> EnableLocalApi { get; private set; } = null!;
    public static ConfigEntry<int> PreferredPort { get; private set; } = null!;
    public static ConfigEntry<bool> AllowLan { get; private set; } = null!;
    public static ConfigEntry<bool> AutoLaunchConsole { get; private set; } = null!;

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
            KeyCode.Alpha1,
            "显示/隐藏 imgui 控制面板热键（默认主键盘数字1）"
        );

        ToggleConsoleKey = config.Bind(
            "Hotkeys",
            "ToggleConsoleKey",
            KeyCode.BackQuote,
            "呼出/收起控制台前端热键（默认 ~ / ` 键，仅配置文件可改，不暴露给前端）"
        );

        EnableIdleRewards = config.Bind(
            "Automation",
            "EnableIdleRewards",
            true,
            "是否自动领取挂机收益"
        );

        EnableHomeGifts = config.Bind(
            "Automation",
            "EnableHomeGifts",
            true,
            "是否自动领取主页小人日常礼物（不会碰带剧情的小人）"
        );

        EnableFreeGems = config.Bind(
            "Automation",
            "EnableFreeGems",
            true,
            "是否自动领取商店每日/每周/每月免费钻石礼包（仅领取价格为0的免费项）"
        );

        EnableUnionRequest = config.Bind(
            "Automation",
            "EnableUnionRequest",
            true,
            "是否自动扫荡每日开放的势力塔"
        );

        EnableDisaster = config.Bind(
            "Automation",
            "EnableDisaster",
            true,
            "是否自动清理每日灾厄（不会碰大灾）"
        );

        EnableEncounterQuest = config.Bind(
            "Automation",
            "EnableEncounterQuest",
            true,
            "是否自动清理探索遭遇关卡（优先活动/SP与经验道具，不可扫荡则自动出击）"
        );

        EnableMission = config.Bind(
            "Automation",
            "EnableMission",
            true,
            "是否自动领取常规任务板奖励"
        );

        EnablePresentBox = config.Bind(
            "Automation",
            "EnablePresentBox",
            true,
            "是否自动领取礼物箱（有期限+无期限）奖励"
        );

        EnableAutoDismissPopups = config.Bind(
            "Automation",
            "EnableAutoDismissPopups",
            true,
            "是否常驻自动处理启动音量提醒、开屏PV、启动单次封面登入以及登录奖励/公告横幅等首登弹窗（独立开关）"
        );

        EventClearingSkipStory = config.Bind(
            "EventClearing",
            "SkipStory",
            false,
            "活动自动开荒时是否自动跳过剧情（默认关闭，仅接管战斗关卡）"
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

        EnableLootCapture = config.Bind(
            "LootCapture",
            "EnableLootCapture",
            true,
            "常驻掉落捕获总开关（关闭则不记录也不统计）"
        );

        MaxCaptureHistory = config.Bind(
            "LootCapture",
            "MaxCaptureHistory",
            500,
            "loot-captures.jsonl 保留的最近捕获条数上限（达到 MaxCaptureHistory + 100 时原子裁剪回该值，默认 600 -> 500）"
        );

        LogCaptureSummary = config.Bind(
            "LootCapture",
            "LogCaptureSummary",
            false,
            "默认关闭以保持日志清洁；开启后每次捕获仅输出 1 行简洁摘要（不含掉落物明细）"
        );

        LootDataDirectory = config.Bind(
            "LootCapture",
            "DataDirectory",
            "",
            "掉落数据文件（loot-captures.jsonl / loot-stats.json）存储目录；留空表示插件目录下 data/"
        );

        EnableLootStats = config.Bind(
            "LootStats",
            "EnableLootStats",
            true,
            "是否启用深渊（Nether1 / Nether2）统计与全量掉落物列表持久化"
        );

        EnableAbyssSl = config.Bind(
            "AbyssSL",
            "EnableAbyssSl",
            false,
            "是否启用深渊 SL（未命中保留条件时自动返回地图）"
        );

        EnableAbyssDefeatProtection = config.Bind(
            "AbyssSL",
            "EnableAbyssDefeatProtection",
            false,
            "是否启用深渊战败/超时拦截保护（独立开关，仅对 Nether1/Nether2 生效，弹回主页 Home）"
        );

        ReturnReadyBufferSeconds = config.Bind(
            "AbyssSL",
            "ReturnReadyBufferSeconds",
            0.35f,
            "内部缓冲：战斗加载就绪后再等待多少秒执行返回地图（仅配置项调整，不暴露给前端；实测允许时可设为 0）"
        );

        ReturnTimeoutSeconds = config.Bind(
            "AbyssSL",
            "ReturnTimeoutSeconds",
            30f,
            "等待战斗场景及区域加载就绪的最大超时秒数"
        );

        EnableGeneralSl = config.Bind(
            "GeneralSL",
            "EnableGeneralSl",
            false,
            "是否启用通用 SL（适用于除深渊与教学/试玩关卡外的战斗，未命中时触发战败并自动点击再挑战）"
        );

        GeneralSlReadyBufferSeconds = config.Bind(
            "GeneralSL",
            "GeneralSlReadyBufferSeconds",
            0.5f,
            "内部缓冲：战斗就绪后再等待多少秒触发战败（Exploration 期间冻结时间，Disaster 不冻结）"
        );

        GeneralSlBattleTimeoutSeconds = config.Bind(
            "GeneralSL",
            "GeneralSlBattleTimeoutSeconds",
            30f,
            "等待战斗场景及战斗就绪的最大超时秒数"
        );

        GeneralSlRetrySettleSeconds = config.Bind(
            "GeneralSL",
            "GeneralSlRetrySettleSeconds",
            1.2f,
            "内部缓冲：战败结算再挑战按钮出现并可点击后再等待多少秒点击"
        );

        GeneralSlRetryTimeoutSeconds = config.Bind(
            "GeneralSL",
            "GeneralSlRetryTimeoutSeconds",
            40f,
            "等待战败结算及再挑战按钮就绪的最大超时秒数"
        );

        EnableLocalApi = config.Bind(
            "WebApi",
            "EnableLocalApi",
            true,
            "是否启动本机 HTTP JSON API（供 Tauri/React 前端连接）"
        );

        PreferredPort = config.Bind(
            "WebApi",
            "PreferredPort",
            4396,
            "本机 HTTP API 首选端口（被占用时自动退回系统分配空闲端口）"
        );

        AllowLan = config.Bind(
            "WebApi",
            "AllowLan",
            false,
            "是否允许局域网设备访问 HTTP API（默认仅监听 127.0.0.1）"
        );

        AutoLaunchConsole = config.Bind(
            "Console",
            "AutoLaunchConsole",
            true,
            "是否在游戏启动加载插件时自动启动控制台前端（仅配置文件可改，不暴露给前端）"
        );
    }
}
