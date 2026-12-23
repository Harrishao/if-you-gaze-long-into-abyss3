using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Project.Api;
using Project.Ingame;
using Project.Ingame.Exploration;
using Project.Nether.FloorSelection;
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

        ConstructorInfo? explorationServiceCtor = AccessTools.Constructor(
            typeof(ExplorationService),
            new[] { typeof(ExplorationService.IExplorationSceneTransitionParam) });

        if (explorationServiceCtor != null)
        {
            _harmony.Patch(
                explorationServiceCtor,
                postfix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(ExplorationParamPostfix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate ExplorationService..ctor(IExplorationSceneTransitionParam).");
        }

        MethodInfo? setExplorationParam = AccessTools.Method(
            typeof(ExplorationService),
            nameof(ExplorationService.SetExplorationParam),
            new[] { typeof(ExplorationService.IExplorationSceneTransitionParam) });

        if (setExplorationParam != null)
        {
            _harmony.Patch(
                setExplorationParam,
                postfix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(ExplorationParamPostfix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate ExplorationService.SetExplorationParam(IExplorationSceneTransitionParam).");
        }

        MethodInfo? floorClick = AccessTools.Method(
            typeof(SubViewController),
            nameof(SubViewController.OnFloorClickedEventAsync),
            new[] { typeof(int), typeof(int) });

        if (floorClick != null)
        {
            _harmony.Patch(
                floorClick,
                prefix: new HarmonyMethod(typeof(BattleLootCaptureHooks), nameof(FloorClickPrefix)));
            patchedCount++;
        }
        else
        {
            Plugin.Log.LogError("[LootCapture] Failed to locate SubViewController.OnFloorClickedEventAsync(int, int).");
        }

        _installed = true;
        Plugin.Log.LogInfo($"[LootCapture] Installed {patchedCount}/5 loot capture & context hooks.");
    }

    private static void ExplorationParamPostfix(ExplorationService.IExplorationSceneTransitionParam __0)
    {
        try
        {
            var netherParam = __0?.TryCast<ExplorationService.NetherParam>();
            if (netherParam == null)
            {
                return;
            }

            NetherContextReader.RecordNetherParam(
                (int)netherParam.QuestType,
                netherParam.QuestId,
                netherParam.MNetherMapFloorId,
                netherParam.FloorLevel,
                netherParam.FloorIndex);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LootCapture] ExplorationParam hook error: {ex.Message}");
        }
    }

    private static void FloorClickPrefix(SubViewController __instance, int __0, int __1)
    {
        try
        {
            NetherContextReader.RecordClickedFloor(__instance, __0, __1);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LootCapture] FloorClick hook error: {ex.Message}");
        }
    }

    private static void ExplorationInitializePostfix(
        ExplorationStageDetailData __instance,
        BattleSessionStatusResponseEntity __0)
    {
        try
        {
            if (__instance == null || __0 == null || !PluginConfig.EnableLootCapture.Value)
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

            string captureTag = $"exp:{__instance.Pointer.ToInt64():X}:{__0.quest_type}:{__0.quest_id}";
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
            Plugin.Log.LogWarning($"[LootCapture] Exploration hook error: {ex.Message}");
        }
    }

    private static void DisasterInitializePostfix(
        DisasterStageDetailData __instance,
        BattleSessionStatusResponseEntity __0)
    {
        try
        {
            if (__instance == null || __0 == null || !PluginConfig.EnableLootCapture.Value)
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
