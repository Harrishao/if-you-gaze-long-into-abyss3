using System;
using System.Reflection;
using Absf;
using HarmonyLib;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Project;
using Project.Ingame;
using Project.Ingame.Exploration.AreaState;
using Project.Ingame.Exploration.AreaState.Result;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IfYouGazeLongIntoAbyss3.Sl.Unity;

public static class AbyssDefeatProtectionHooks
{
    public const string HarmonyId = "com.harrishao.if-you-gaze-long-into-abyss3.abyss-defeat-protection";

    private static bool _installed;
    private static Harmony? _harmony;

    public static void Install()
    {
        if (_installed)
        {
            return;
        }

        _harmony = new Harmony(HarmonyId);
        int primaryPatched = 0;

        MethodInfo? defeatStateBegin = AccessTools.Method(
            typeof(ResultDefeatState),
            "OnStateBeginInternal",
            Type.EmptyTypes);
        if (defeatStateBegin != null)
        {
            _harmony.Patch(
                defeatStateBegin,
                prefix: new HarmonyMethod(typeof(AbyssDefeatProtectionHooks), nameof(ResultDefeatStateBeginPrefix)));
            primaryPatched++;
        }
        else
        {
            Plugin.Log.LogWarning("[AbyssDefeatProtection] Failed to locate ResultDefeatState.OnStateBeginInternal().");
        }

        MethodInfo? areaResultDefeat = AccessTools.Method(
            typeof(ExplorationAreaManager),
            nameof(ExplorationAreaManager.ResultDefeat),
            Type.EmptyTypes);
        if (areaResultDefeat != null)
        {
            _harmony.Patch(
                areaResultDefeat,
                prefix: new HarmonyMethod(typeof(AbyssDefeatProtectionHooks), nameof(AreaManagerResultDefeatPrefix)));
            primaryPatched++;
        }
        else
        {
            Plugin.Log.LogWarning("[AbyssDefeatProtection] Failed to locate ExplorationAreaManager.ResultDefeat().");
        }

        MethodInfo? areaResultTimeOver = AccessTools.Method(
            typeof(ExplorationAreaManager),
            nameof(ExplorationAreaManager.ResultTimeOver),
            Type.EmptyTypes);
        if (areaResultTimeOver != null)
        {
            _harmony.Patch(
                areaResultTimeOver,
                prefix: new HarmonyMethod(typeof(AbyssDefeatProtectionHooks), nameof(AreaManagerResultTimeOverPrefix)));
            primaryPatched++;
        }
        else
        {
            Plugin.Log.LogWarning("[AbyssDefeatProtection] Failed to locate ExplorationAreaManager.ResultTimeOver().");
        }

        // Do NOT patch ResultDefeatState.SequenceAsync or ResultBehaviourBase.TransitionAsync:
        // both accept an 8-byte CancellationToken (Il2CppSystem.ValueType). On Windows x64,
        // Il2CppInterop.HarmonySupport 1.5.3 unconditionally marshals every original parameter
        // using Ldarg + il2cpp_value_box, corrupting by-value structs even when omitted by the prefix.

        _installed = true;
        Plugin.Log.LogInfo($"[AbyssDefeatProtection] Installed primary={primaryPatched}/3 hooks.");
    }

    private static bool OnDefeatTriggered(string triggerName)
    {
        if (!PluginConfig.EnableAbyssDefeatProtection.Value)
        {
            return true;
        }

        string activeScene = string.Empty;
        try
        {
            activeScene = SceneManager.GetActiveScene().name ?? string.Empty;
        }
        catch
        {
            return true;
        }

        if (!string.Equals(activeScene, AbyssSlCoordinator.BattleSceneName, StringComparison.Ordinal))
        {
            return true;
        }

        if (!AbyssSlRuntimeHost.IsNetherBattleActive)
        {
            return true;
        }

        if (!AbyssSlRuntimeHost.TryConsumeDefeatInterception())
        {
            return false;
        }

        Plugin.Log.LogWarning($"[AbyssDefeatProtection] Intercepted {triggerName} in Nether battle; returning to Home.");

        try
        {
            Time.timeScale = 1f;
            SceneTransitionUtility.ChangeSceneTop(TransitionSceneId.Home, SceneLoadMode.NewSceneClearHistory);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[AbyssDefeatProtection] Failed to transition to Home: {ex.Message}");
        }

        return false;
    }

    private static bool ResultDefeatStateBeginPrefix() =>
        OnDefeatTriggered("ResultDefeatState.OnStateBeginInternal");

    private static bool AreaManagerResultDefeatPrefix() =>
        OnDefeatTriggered("ExplorationAreaManager.ResultDefeat");

    private static bool AreaManagerResultTimeOverPrefix() =>
        OnDefeatTriggered("ExplorationAreaManager.ResultTimeOver");
}
