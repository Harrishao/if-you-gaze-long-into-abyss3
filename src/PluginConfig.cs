using BepInEx.Configuration;
using UnityEngine;

namespace IfYouGazeLongIntoAbyss3;

public static class PluginConfig
{
    public static ConfigEntry<bool> EnableDebugDumpHotkey { get; private set; } = null!;
    public static ConfigEntry<KeyCode> DumpUiKey { get; private set; } = null!;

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
    }
}
