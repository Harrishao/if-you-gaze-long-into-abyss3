using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Loot;

public class NetherContextResolverTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 23, 14, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(3, 9202)]
    [InlineData(4, 10370106)]
    [InlineData(5, 1001)]
    public void Resolve_NonNetherQuestType_ReturnsNonNetherUnknown(int questType, long questId)
    {
        var live = new NetherParamSignal(BaseTime, questType, questId, 100, 40, 1, "Live");
        var hook = new NetherParamSignal(BaseTime, questType, questId, 100, 40, 1, "Hook");
        var fallback = new NetherDataFallbackSignal(40, 1);

        ResolvedNetherContext result = NetherContextResolver.Resolve(
            questType,
            questId,
            BaseTime,
            live,
            hook,
            fallback,
            _ => 2,
            _ => 2,
            (_, _, _) => (100, 2));

        Assert.Null(result.FloorLevel);
        Assert.Null(result.FloorIndex);
        Assert.Equal(LootBattleCategory.Unknown, result.BattleCategory);
        Assert.Equal("NonNether", result.ResolutionSource);
        Assert.Equal(0, result.ResolvedMapFloorId);
        Assert.Equal(0, result.ResolvedRawFloorType);
    }

    [Fact]
    public void Resolve_LiveParam_TakesPriorityAndResolvesViaMaster()
    {
        var live = new NetherParamSignal(BaseTime.AddMinutes(-10), 110, 74, 501, 40, 1, "LiveExplorationScene");
        var hook = new NetherParamSignal(BaseTime, 110, 74, 502, 41, 0, "ChangeSceneToNetherBattle");
        var fallback = new NetherDataFallbackSignal(30, 2);

        ResolvedNetherContext result = NetherContextResolver.Resolve(
            110,
            74,
            BaseTime,
            live,
            hook,
            fallback,
            id => id == 501 ? 2 : 1,
            id => id == 501 ? 3 : 1,
            (_, _, _) => (999, 1));

        Assert.Equal(40, result.FloorLevel);
        Assert.Equal(1, result.FloorIndex);
        Assert.Equal(LootBattleCategory.Boss, result.BattleCategory);
        Assert.Equal("LiveParam:Master", result.ResolutionSource);
        Assert.Equal(501, result.ResolvedMapFloorId);
        Assert.Equal(2, result.ResolvedRawFloorType);
    }

    [Fact]
    public void Resolve_LiveParam_FallsBackToModelByIdWhenMasterMisses()
    {
        var live = new NetherParamSignal(BaseTime, 110, 82, 601, 41, 1, "LiveExplorationScene");

        ResolvedNetherContext result = NetherContextResolver.Resolve(
            110,
            82,
            BaseTime,
            live,
            hookParamSignal: null,
            dataFallback: null,
            _ => null,
            id => id == 601 ? 3 : null,
            (_, _, _) => (999, 1));

        Assert.Equal(41, result.FloorLevel);
        Assert.Equal(1, result.FloorIndex);
        Assert.Equal(LootBattleCategory.MiniBoss, result.BattleCategory);
        Assert.Equal("LiveParam:ModelById", result.ResolutionSource);
        Assert.Equal(601, result.ResolvedMapFloorId);
        Assert.Equal(3, result.ResolvedRawFloorType);
    }

    [Fact]
    public void Resolve_LiveParam_FallsBackToExactApiCoordsWhenMapFloorIdMissing()
    {
        var live = new NetherParamSignal(BaseTime, 111, 297, 0, 7, 1, "LiveExplorationScene");

        ResolvedNetherContext result = NetherContextResolver.Resolve(
            111,
            297,
            BaseTime,
            live,
            hookParamSignal: null,
            dataFallback: null,
            _ => null,
            _ => null,
            (netherType, lv, idx) => (netherType, lv, idx) == (2, 7, 1) ? (777, 3) : (888, 1));

        Assert.Equal(7, result.FloorLevel);
        Assert.Equal(1, result.FloorIndex);
        Assert.Equal(LootBattleCategory.MiniBoss, result.BattleCategory);
        Assert.Equal("LiveParam:ApiCoords", result.ResolutionSource);
        Assert.Equal(777, result.ResolvedMapFloorId);
        Assert.Equal(3, result.ResolvedRawFloorType);
    }

    [Fact]
    public void Resolve_LiveParamMismatch_RejectsAndFallsThroughToHookParam()
    {
        var wrongQuestType = new NetherParamSignal(BaseTime, 111, 74, 501, 40, 1, "Live");
        var hook = new NetherParamSignal(BaseTime.AddSeconds(-5), 110, 74, 610, 40, 1, "ChangeSceneToNetherBattle");

        ResolvedNetherContext result = NetherContextResolver.Resolve(
            110,
            74,
            BaseTime,
            wrongQuestType,
            hook,
            dataFallback: null,
            id => id == 610 ? 2 : 1,
            _ => null,
            (_, _, _) => null);

        Assert.Equal(40, result.FloorLevel);
        Assert.Equal(1, result.FloorIndex);
        Assert.Equal(LootBattleCategory.Boss, result.BattleCategory);
        Assert.Equal("HookParam:Master", result.ResolutionSource);
        Assert.Equal(610, result.ResolvedMapFloorId);
        Assert.Equal(2, result.ResolvedRawFloorType);

        var wrongQuestId = new NetherParamSignal(BaseTime, 110, 999, 501, 45, 0, "Live");

        ResolvedNetherContext result2 = NetherContextResolver.Resolve(
            110,
            74,
            BaseTime,
            wrongQuestId,
            hook,
            dataFallback: null,
            id => id == 610 ? 2 : 1,
            _ => null,
            (_, _, _) => null);

        Assert.Equal(40, result2.FloorLevel);
        Assert.Equal(LootBattleCategory.Boss, result2.BattleCategory);
        Assert.Equal("HookParam:Master", result2.ResolutionSource);
    }

    [Theory]
    [InlineData(110, 1, 701, 1, "HookParam:Master", LootBattleCategory.Normal)]
    [InlineData(111, 2, 801, 3, "HookParam:Master", LootBattleCategory.MiniBoss)]
    public void Resolve_HookParamWithinFreshnessWindow_ResolvesNether1AndNether2(
        int questType,
        int expectedNetherType,
        long mapFloorId,
        int rawType,
        string expectedSource,
        LootBattleCategory expectedCategory)
    {
        var hook = new NetherParamSignal(
            BaseTime - NetherContextResolver.SignalFreshnessWindow,
            questType,
            QuestId: 0,
            mapFloorId,
            FloorLevel: 12,
            FloorIndex: 2,
            "ChangeSceneToNetherBattle");

        ResolvedNetherContext result = NetherContextResolver.Resolve(
            questType,
            questId: 296,
            BaseTime,
            liveParamSignal: null,
            hook,
            dataFallback: null,
            id => id == mapFloorId ? rawType : null,
            _ => null,
            (nt, _, _) => nt == expectedNetherType ? (mapFloorId, rawType) : null);

        Assert.Equal(12, result.FloorLevel);
        Assert.Equal(2, result.FloorIndex);
        Assert.Equal(expectedCategory, result.BattleCategory);
        Assert.Equal(expectedSource, result.ResolutionSource);
        Assert.Equal(mapFloorId, result.ResolvedMapFloorId);
        Assert.Equal(rawType, result.ResolvedRawFloorType);
    }

    [Fact]
    public void Resolve_HookParamModelByIdAndApiCoords_ResolveCorrectly()
    {
        var hookModel = new NetherParamSignal(BaseTime.AddSeconds(-10), 110, 78, 901, 42, 0, "Hook");
        ResolvedNetherContext byModel = NetherContextResolver.Resolve(
            110,
            78,
            BaseTime,
            liveParamSignal: null,
            hookModel,
            dataFallback: null,
            _ => null,
            id => id == 901 ? 1 : null,
            (_, _, _) => null);

        Assert.Equal(LootBattleCategory.Normal, byModel.BattleCategory);
        Assert.Equal("HookParam:ModelById", byModel.ResolutionSource);
        Assert.Equal(901, byModel.ResolvedMapFloorId);
        Assert.Equal(1, byModel.ResolvedRawFloorType);

        var hookApi = new NetherParamSignal(BaseTime.AddSeconds(-10), 111, 296, 0, 8, 2, "Hook");
        ResolvedNetherContext byApi = NetherContextResolver.Resolve(
            111,
            296,
            BaseTime,
            liveParamSignal: null,
            hookApi,
            dataFallback: null,
            _ => null,
            _ => null,
            (nt, lv, idx) => (nt, lv, idx) == (2, 8, 2) ? (902, 2) : null);

        Assert.Equal(LootBattleCategory.Boss, byApi.BattleCategory);
        Assert.Equal("HookParam:ApiCoords", byApi.ResolutionSource);
        Assert.Equal(902, byApi.ResolvedMapFloorId);
        Assert.Equal(2, byApi.ResolvedRawFloorType);
    }

    [Fact]
    public void Resolve_StaleHookParam_IsRejected()
    {
        var staleHook = new NetherParamSignal(
            BaseTime - NetherContextResolver.SignalFreshnessWindow - TimeSpan.FromSeconds(1),
            110,
            74,
            501,
            40,
            1,
            "Hook");

        ResolvedNetherContext result = NetherContextResolver.Resolve(
            110,
            74,
            BaseTime,
            liveParamSignal: null,
            staleHook,
            dataFallback: null,
            id => id == 501 ? 2 : null,
            _ => null,
            (_, _, _) => null);

        Assert.Null(result.FloorLevel);
        Assert.Null(result.FloorIndex);
        Assert.Equal(LootBattleCategory.Unknown, result.BattleCategory);
        Assert.Equal("Unresolved", result.ResolutionSource);
    }

    [Fact]
    public void Resolve_DataFallback_UsesExactApiCoordsAndNeverFuzzyMatchesAdjacentFloors()
    {
        var exactFallback = new NetherDataFallbackSignal(40, 1);
        var map = new Dictionary<(int, int, int), (long, int)>
        {
            [(1, 39, 1)] = (391, 1),
            [(1, 41, 1)] = (411, 3),
            [(1, 40, 0)] = (400, 1)
        };

        ResolvedNetherContext missingExact = NetherContextResolver.Resolve(
            110,
            74,
            BaseTime,
            liveParamSignal: null,
            hookParamSignal: null,
            exactFallback,
            _ => null,
            _ => null,
            (nt, lv, idx) => map.TryGetValue((nt, lv, idx), out var found) ? found : null);

        Assert.Equal(40, missingExact.FloorLevel);
        Assert.Equal(1, missingExact.FloorIndex);
        Assert.Equal(LootBattleCategory.Unknown, missingExact.BattleCategory);
        Assert.Equal("Unresolved", missingExact.ResolutionSource);
        Assert.Equal(0, missingExact.ResolvedMapFloorId);
        Assert.Equal(0, missingExact.ResolvedRawFloorType);

        map[(1, 40, 1)] = (401, 2);
        ResolvedNetherContext foundExact = NetherContextResolver.Resolve(
            110,
            74,
            BaseTime,
            liveParamSignal: null,
            hookParamSignal: null,
            exactFallback,
            _ => null,
            _ => null,
            (nt, lv, idx) => map.TryGetValue((nt, lv, idx), out var found) ? found : null);

        Assert.Equal(40, foundExact.FloorLevel);
        Assert.Equal(1, foundExact.FloorIndex);
        Assert.Equal(LootBattleCategory.Boss, foundExact.BattleCategory);
        Assert.Equal("ApiCoords", foundExact.ResolutionSource);
        Assert.Equal(401, foundExact.ResolvedMapFloorId);
        Assert.Equal(2, foundExact.ResolvedRawFloorType);
    }

    [Fact]
    public void Resolve_EventFloorType_MapsToEventCategory()
    {
        var live = new NetherParamSignal(BaseTime, 110, 68, 370, 37, 2, "Live");

        ResolvedNetherContext result = NetherContextResolver.Resolve(
            110,
            68,
            BaseTime,
            live,
            hookParamSignal: null,
            dataFallback: null,
            id => id == 370 ? 4 : null,
            _ => null,
            (_, _, _) => null);

        Assert.Equal(LootBattleCategory.Event, result.BattleCategory);
        Assert.Equal("LiveParam:Master", result.ResolutionSource);
        Assert.Equal(4, result.ResolvedRawFloorType);
    }

    [Fact]
    public void Resolve_PartialCoordinates_MergeWithoutOverwritingAuthoritativeParamValues()
    {
        var live = new NetherParamSignal(BaseTime, 110, 74, 0, FloorLevel: 40, FloorIndex: -1, "Live");
        var fallback = new NetherDataFallbackSignal(FloorLevel: 99, FloorIndex: 1);

        ResolvedNetherContext result = NetherContextResolver.Resolve(
            110,
            74,
            BaseTime,
            live,
            hookParamSignal: null,
            fallback,
            _ => null,
            _ => null,
            (nt, lv, idx) => (nt, lv, idx) == (1, 40, 1) ? (401, 2) : null);

        Assert.Equal(40, result.FloorLevel);
        Assert.Equal(1, result.FloorIndex);
        Assert.Equal(LootBattleCategory.Boss, result.BattleCategory);
        Assert.Equal("ApiCoords", result.ResolutionSource);
        Assert.Equal(401, result.ResolvedMapFloorId);
        Assert.Equal(2, result.ResolvedRawFloorType);
    }
}
