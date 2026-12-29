using System.IO;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using IfYouGazeLongIntoAbyss3.AbyssNav.Unity;
using IfYouGazeLongIntoAbyss3.Automation.Unity;
using IfYouGazeLongIntoAbyss3.Diagnostics;
using IfYouGazeLongIntoAbyss3.Loot.Unity;
using IfYouGazeLongIntoAbyss3.Sl.Unity;
using IfYouGazeLongIntoAbyss3.WebApi.Unity;
using Il2CppInterop.Runtime.Injection;

namespace IfYouGazeLongIntoAbyss3;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public class Plugin : BasePlugin
{
    public static new ManualLogSource Log { get; private set; } = null!;

    public override void Load()
    {
        Log = base.Log;
        PluginLogRuntimeHost.Initialize(Log);

        Log.LogInfo($"Initializing {MyPluginInfo.PLUGIN_NAME} v{MyPluginInfo.PLUGIN_VERSION}...");

        PluginConfig.Init(Config);

        LootRuntimeHost.Initialize();
        BundledRules.InstallMissing(
            Path.Combine(Paths.PluginPath, MyPluginInfo.PLUGIN_NAME),
            LootRuntimeHost.DataDirectory,
            message => Log.LogWarning(message));
        AbyssSlRuntimeHost.Initialize();
        GeneralSlRuntimeHost.Initialize();
        AbyssNavRuntimeHost.Initialize();
        PopupExceptionHooks.Install();
        EventPreloadProbe.InstallHooks();
        Reappraisal.Unity.AppraisalHooks.Install();

        ClassInjector.RegisterTypeInIl2Cpp<Behaviour>();
        AddComponent<Behaviour>();

        LocalApiServer.Start(new PluginApiBackend());
        ConsoleLauncher.TryAutoLaunch();

        Log.LogInfo($"{MyPluginInfo.PLUGIN_NAME} loaded successfully.");
    }
}

public static class MyPluginInfo
{
    public const string PLUGIN_GUID = "com.harrishao.if-you-gaze-long-into-abyss3";
    public const string PLUGIN_NAME = "IfYouGazeLongIntoAbyss3";
    public const string PLUGIN_VERSION = "0.1.0";
}
