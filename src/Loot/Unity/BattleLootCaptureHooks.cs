using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Project.Api;
using Project.Ingame;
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

        _installed = true;
        Plugin.Log.LogInfo($"[LootCapture] Installed {patchedCount}/2 battle capture hooks.");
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
