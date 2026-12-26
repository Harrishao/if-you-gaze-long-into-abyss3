using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Unity;
using Project.Api;
using Project.Ingame;
using Project.Ingame.Exploration;
using Project.Master;
using Project.Nether;
using Project.Nether.FloorSelection;
using DisasterService = Project.Ingame.Disaster.DisasterService;
using DisasterStageDetailData = Project.Ingame.Disaster.StageDetailData;
using ExplorationStageDetailData = Project.Ingame.Exploration.StageDetailData;

namespace IfYouGazeLongIntoAbyss3.Loot.Unity;

public static class BattleLootCaptureHooks
{
    public const string HarmonyId = "com.harrishao.if-you-gaze-long-into-abyss3.loot-capture";

    private static bool _installed;
    private static Harmony? _harmony;

    public static void Install()
    {
        if (_installed)
        {
            return;
        }

        _harmony = new Harmony(HarmonyId);
        int patchedCount = 0;

        MethodInfo? explorationInit = AccessTools.Method(
            typeof(ExplorationStageDetailData),
            nameof(ExplorationStageDetailData.Initialize),
            new[] { typeof(BattleSessionStatusResponseEntity), typeof(long) });

        if (explorationInit != null)
        {
            _harmony.Patch(
                explorationInit,
                postfix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(ExplorationInitializePostfix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate Exploration.StageDetailData.Initialize(BattleSessionStatusResponseEntity, long).");
        }

        MethodInfo? disasterInit = AccessTools.Method(
            typeof(DisasterStageDetailData),
            nameof(DisasterStageDetailData.Initialize),
            new[] { typeof(BattleSessionStatusResponseEntity) });

        if (disasterInit != null)
        {
            _harmony.Patch(
                disasterInit,
                postfix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(DisasterInitializePostfix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate Disaster.StageDetailData.Initialize(BattleSessionStatusResponseEntity).");
        }

        MethodInfo? changeToNetherBattle = AccessTools.Method(
            typeof(NetherUtility),
            nameof(NetherUtility.ChangeSceneToNetherBattle),
            new[] { typeof(ExplorationService.NetherParam) });

        if (changeToNetherBattle != null)
        {
            _harmony.Patch(
                changeToNetherBattle,
                prefix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(ChangeSceneToNetherBattlePrefix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate NetherUtility.ChangeSceneToNetherBattle(NetherParam).");
        }

        MethodInfo? explorationSetting = AccessTools.Method(
            typeof(ExplorationScene),
            nameof(ExplorationScene.Setting),
            new[] { typeof(ExplorationService.IExplorationSceneTransitionParam) });

        if (explorationSetting != null)
        {
            _harmony.Patch(
                explorationSetting,
                prefix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(ExplorationSceneSettingPrefix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate ExplorationScene.Setting(IExplorationSceneTransitionParam).");
        }

        MethodInfo? setExplorationParam = AccessTools.Method(
            typeof(ExplorationService),
            nameof(ExplorationService.SetExplorationParam),
            new[] { typeof(ExplorationService.IExplorationSceneTransitionParam) });

        if (setExplorationParam != null)
        {
            _harmony.Patch(
                setExplorationParam,
                postfix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(SetExplorationParamPostfix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate ExplorationService.SetExplorationParam(IExplorationSceneTransitionParam).");
        }

        MethodInfo? mapUpdateView = AccessTools.Method(
            typeof(NetherMapViewController),
            nameof(NetherMapViewController.UpdateView),
            new[] { typeof(NetherType), typeof(NetherMapModel), typeof(NetherFloorModel), typeof(int) });

        if (mapUpdateView != null)
        {
            _harmony.Patch(
                mapUpdateView,
                postfix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(MapUpdateViewPostfix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate NetherMapViewController.UpdateView(NetherType, NetherMapModel, NetherFloorModel, int).");
        }

        MethodInfo? explorationTerminate = AccessTools.Method(
            typeof(ExplorationStageDetailData),
            nameof(ExplorationStageDetailData.Terminate),
            Type.EmptyTypes);

        if (explorationTerminate != null)
        {
            _harmony.Patch(
                explorationTerminate,
                prefix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(ExplorationTerminatePrefix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate Exploration.StageDetailData.Terminate().");
        }

        // Do NOT patch Disaster.StageDetailData.OnTerminate(): it is an empty stub ICF-folded
        // with ~39,978 unrelated methods in IL2CPP and causes an immediate AccessViolationException.
        // DisasterService.OnTerminate() has a real body (unique RVA) and exposes StageDetailData.
        MethodInfo? disasterTerminate = AccessTools.Method(
            typeof(DisasterService),
            nameof(DisasterService.OnTerminate),
            Type.EmptyTypes);

        if (disasterTerminate != null)
        {
            _harmony.Patch(
                disasterTerminate,
                prefix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(DisasterTerminatePrefix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate DisasterService.OnTerminate().");
        }

        _installed = true;
        Plugin.Log.LogInfo($"[LootCapture] Installed {patchedCount}/8 loot capture & context hooks.");
    }

    private static void ExplorationTerminatePrefix(ExplorationStageDetailData __instance)
    {
        try
        {
            if (__instance != null)
            {
                long stagePtr = __instance.Pointer.ToInt64();
                AbyssSlRuntimeHost.OnExplorationStageTerminated(stagePtr);
                GeneralSlRuntimeHost.OnExplorationStageTerminated(stagePtr);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LootCapture] Exploration.Terminate hook error: {ex.Message}");
        }
    }

    private static void DisasterTerminatePrefix(DisasterService __instance)
    {
        try
        {
            DisasterStageDetailData? stageData = __instance?.StageDetailData;
            if (stageData != null && stageData.Pointer != IntPtr.Zero)
            {
                GeneralSlRuntimeHost.OnDisasterStageTerminated(stageData.Pointer.ToInt64());
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LootCapture] DisasterService.OnTerminate hook error: {ex.Message}");
        }
    }

    private static void ChangeSceneToNetherBattlePrefix(ExplorationService.NetherParam __0)
    {
        try
        {
            NetherContextReader.RecordHookNetherParam(__0, "ChangeSceneToNetherBattle");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LootCapture] ChangeSceneToNetherBattle hook error: {ex.Message}");
        }
    }

    private static void ExplorationSceneSettingPrefix(ExplorationService.IExplorationSceneTransitionParam __0)
    {
        try
        {
            NetherContextReader.RecordHookNetherParam(
                __0?.TryCast<ExplorationService.NetherParam>(),
                "ExplorationScene.Setting");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LootCapture] ExplorationScene.Setting hook error: {ex.Message}");
        }
    }

    private static void SetExplorationParamPostfix(ExplorationService.IExplorationSceneTransitionParam __0)
    {
        try
        {
            NetherContextReader.RecordHookNetherParam(
                __0?.TryCast<ExplorationService.NetherParam>(),
                "SetExplorationParam");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LootCapture] SetExplorationParam hook error: {ex.Message}");
        }
    }

    private static void MapUpdateViewPostfix(NetherType __0, NetherMapModel __1)
    {
        try
        {
            NetherContextReader.RecordMapModelSnapshot(__0, __1);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LootCapture] NetherMapViewController.UpdateView hook error: {ex.Message}");
        }
    }

    private static void ExplorationInitializePostfix(
        ExplorationStageDetailData __instance,
        BattleSessionStatusResponseEntity __0)
    {
        try
        {
            if (__instance == null || __0 == null)
            {
                return;
            }

            long stagePtr = __instance.Pointer.ToInt64();
            AbyssSlRuntimeHost.OnExplorationStageInitialized(
                stagePtr,
                __0.quest_type,
                __0.stage_type);
            GeneralSlRuntimeHost.OnExplorationStageInitialized(
                stagePtr,
                __0.quest_type,
                __0.quest_id,
                __0.stage_type);

            if (!PluginConfig.EnableLootCapture.Value)
            {
                return;
            }

            var drops = new List<RawBattleDrop>();
            AppendDropModels(drops, __instance.CalcAllFloorsDropModels());
            AppendDropModels(drops, __instance.CalcAllFloorsRewardDropModels());

            if (drops.Count == 0 && !string.IsNullOrEmpty(__0.stage_detail))
            {
                drops.AddRange(LootItemClassifier.ParseStageDetailDrops(__0.stage_detail));
            }

            NetherParamSignal? liveParam = __0.quest_type is 110 or 111
                ? NetherContextReader.TryReadLiveNetherParam(__instance)
                : null;

            string captureTag = $"exp:{__instance.Pointer.ToInt64():X}:{__0.quest_type}:{__0.quest_id}";
            LootRuntimeHost.EnqueueRawCapture(new PendingHookCapture(
                DateTimeOffset.UtcNow,
                __0.quest_type,
                __0.quest_id,
                __0.stage_type,
                drops,
                captureTag,
                liveParam));
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LootCapture] Exploration hook error: {ex.Message}");
        }
    }

    private static void DisasterInitializePostfix(
        DisasterStageDetailData __instance,
        BattleSessionStatusResponseEntity __0)
    {
        try
        {
            if (__instance == null || __0 == null)
            {
                return;
            }

            AbyssSlRuntimeHost.OnNonNetherBattleInitialized();
            GeneralSlRuntimeHost.OnDisasterStageInitialized(
                __instance.Pointer.ToInt64(),
                __0.quest_type,
                __0.quest_id,
                __0.stage_type);

            if (!PluginConfig.EnableLootCapture.Value)
            {
                return;
            }

            List<RawBattleDrop> drops = LootItemClassifier.ParseStageDetailDrops(__0.stage_detail);
            string captureTag = $"dis:{__instance.Pointer.ToInt64():X}:{__0.quest_type}:{__0.quest_id}";
            LootRuntimeHost.EnqueueRawCapture(new PendingHookCapture(
                DateTimeOffset.UtcNow,
                __0.quest_type,
                __0.quest_id,
                __0.stage_type,
                drops,
                captureTag));
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LootCapture] Disaster hook error: {ex.Message}");
        }
    }

    private static void AppendDropModels(
        List<RawBattleDrop> target,
        Il2CppSystem.Collections.Generic.List<StageDetailDropModel>? source)
    {
        if (source == null)
        {
            return;
        }

        for (int i = 0; i < source.Count; i++)
        {
            StageDetailDropModel? model = source[i];
            if (model == null)
            {
                continue;
            }

            target.Add(new RawBattleDrop(
                model.sid,
                (int)model.content_type,
                model.content_id,
                model.amount,
                (int)model.rarity_level,
                model.is_rare_drop));
        }
    }
}
