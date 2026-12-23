using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Loot;

public class NetherContextResolverTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 13, 20, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, LootBattleCategory.Normal)]
    [InlineData(2, LootBattleCategory.Boss)]
    [InlineData(3, LootBattleCategory.MiniBoss)]
    [InlineData(4, LootBattleCategory.Event)]
    public void Resolve_PrefersFreshNetherParamViaMasterFloorId_OverStaleFallback(
        int masterFloorType,
        LootBattleCategory expected)
    {
        var param = new NetherParamSignal(
            CapturedAtUtc: Now.AddSeconds(-5),
            QuestType: 110,
            QuestId: 63,
            MapFloorId: 3001,
            FloorLevel: 34,
            FloorIndex: 2);

        var fallback = new NetherDataFallbackSignal(FloorLevel: 30, FloorIndex: 0);

        var result = NetherContextResolver.Resolve(
            questType: 110,
            questId: 63,
            nowUtc: Now,
            paramSignal: param,
            clickSignal: null,
            dataFallback: fallback,
            lookupMasterFloorType: id => id == 3001 ? masterFloorType : null,
            lookupMapRegistryFloorType: (_, _, _) => null,
            lookupUnambiguousStageCategory: _ => LootBattleCategory.Boss);

        Assert.Equal(34, result.FloorLevel);
        Assert.Equal(2, result.FloorIndex);
        Assert.Equal(expected, result.BattleCategory);
    }

    [Fact]
    public void Resolve_Nether2_IgnoresNether1Signals_AndFallsBackToClickOrRegistryOrStage()
    {
        var wrongNether1Param = new NetherParamSignal(
            Now.AddSeconds(-2), QuestType: 110, QuestId: 63, MapFloorId: 1001, FloorLevel: 31, FloorIndex: 2);
        var wrongNether1Click = new NetherClickSignal(
            Now.AddSeconds(-2), NetherTypeCode: 1, MapFloorId: 1001, FloorLevel: 31, FloorIndex: 2, RawFloorType: 2);

        var fallback = new NetherDataFallbackSignal(FloorLevel: 6, FloorIndex: 0);

        var fromRegistry = NetherContextResolver.Resolve(
            questType: 111,
            questId: 294,
            nowUtc: Now,
            paramSignal: wrongNether1Param,
            clickSignal: wrongNether1Click,
            dataFallback: fallback,
            lookupMasterFloorType: id => id == 1001 ? 2 : null,
            lookupMapRegistryFloorType: (netherCode, lv, idx) =>
                netherCode == 2 && lv == 6 && idx == 0 ? 3 : null,
            lookupUnambiguousStageCategory: _ => LootBattleCategory.Normal);

        Assert.Equal(6, fromRegistry.FloorLevel);
        Assert.Equal(0, fromRegistry.FloorIndex);
        Assert.Equal(LootBattleCategory.MiniBoss, fromRegistry.BattleCategory);

        // When registry also misses, fall back to unambiguous stage category
        var fromStage = NetherContextResolver.Resolve(
            questType: 111,
            questId: 294,
            nowUtc: Now,
            paramSignal: wrongNether1Param,
            clickSignal: wrongNether1Click,
            dataFallback: fallback,
            lookupMasterFloorType: _ => null,
            lookupMapRegistryFloorType: (_, _, _) => null,
            lookupUnambiguousStageCategory: qid => qid == 294 ? LootBattleCategory.MiniBoss : LootBattleCategory.Unknown);

        Assert.Equal(LootBattleCategory.MiniBoss, fromStage.BattleCategory);
    }

    [Fact]
    public void Resolve_UsesClickSignalWhenParamMissingOrCategoryUnknownAndCoordinatesCompatible()
    {
        var click = new NetherClickSignal(
            Now.AddSeconds(-3),
            NetherTypeCode: 2,
            MapFloorId: 5002,
            FloorLevel: 6,
            FloorIndex: 0,
            RawFloorType: 3);

        var result = NetherContextResolver.Resolve(
            questType: 111,
            questId: 294,
            nowUtc: Now,
            paramSignal: null,
            clickSignal: click,
            dataFallback: null,
            lookupMasterFloorType: _ => null,
            lookupMapRegistryFloorType: (_, _, _) => null,
            lookupUnambiguousStageCategory: _ => LootBattleCategory.Unknown);

        Assert.Equal(6, result.FloorLevel);
        Assert.Equal(0, result.FloorIndex);
        Assert.Equal(LootBattleCategory.MiniBoss, result.BattleCategory);

        // Conflicting click coordinates must NOT override category of a known param floor
        var paramUnknownMaster = new NetherParamSignal(
            Now.AddSeconds(-1), QuestType: 111, QuestId: 294, MapFloorId: 9999, FloorLevel: 7, FloorIndex: 1);
        var conflictResult = NetherContextResolver.Resolve(
            questType: 111,
            questId: 294,
            nowUtc: Now,
            paramSignal: paramUnknownMaster,
            clickSignal: click,
            dataFallback: null,
            lookupMasterFloorType: _ => null,
            lookupMapRegistryFloorType: (_, _, _) => null,
            lookupUnambiguousStageCategory: _ => LootBattleCategory.Unknown);

        Assert.Equal(7, conflictResult.FloorLevel);
        Assert.Equal(1, conflictResult.FloorIndex);
        Assert.Equal(LootBattleCategory.Unknown, conflictResult.BattleCategory);
    }

    [Fact]
    public void Resolve_IgnoresSignalsOlderThan120Seconds()
    {
        var staleParam = new NetherParamSignal(
            Now.AddSeconds(-121), QuestType: 110, QuestId: 63, MapFloorId: 3001, FloorLevel: 31, FloorIndex: 2);
        var staleClick = new NetherClickSignal(
            Now.AddSeconds(-121), NetherTypeCode: 1, MapFloorId: 3001, FloorLevel: 31, FloorIndex: 2, RawFloorType: 2);

        var result = NetherContextResolver.Resolve(
            questType: 110,
            questId: 63,
            nowUtc: Now,
            paramSignal: staleParam,
            clickSignal: staleClick,
            dataFallback: new NetherDataFallbackSignal(FloorLevel: 34, FloorIndex: 2),
            lookupMasterFloorType: _ => 2,
            lookupMapRegistryFloorType: (_, _, _) => null,
            lookupUnambiguousStageCategory: _ => LootBattleCategory.Unknown);

        Assert.Equal(34, result.FloorLevel);
        Assert.Equal(2, result.FloorIndex);
        Assert.Equal(LootBattleCategory.Unknown, result.BattleCategory);
    }

    [Fact]
    public void Resolve_UsesMapRegistryForParamCoordinatesBeforeStageFallback()
    {
        var param = new NetherParamSignal(
            Now.AddSeconds(-1), QuestType: 110, QuestId: 63, MapFloorId: 0, FloorLevel: 32, FloorIndex: 2);

        var result = NetherContextResolver.Resolve(
            questType: 110,
            questId: 63,
            nowUtc: Now,
            paramSignal: param,
            clickSignal: null,
            dataFallback: null,
            lookupMasterFloorType: _ => null,
            lookupMapRegistryFloorType: (netherCode, lv, idx) =>
                netherCode == 1 && lv == 32 && idx == 2 ? 1 : null,
            lookupUnambiguousStageCategory: _ => LootBattleCategory.Boss);

        Assert.Equal(LootBattleCategory.Normal, result.BattleCategory);
    }

    [Fact]
    public void ResolveUnambiguousStageCategory_RequiresSingleDistinctKnownCategory()
    {
        Assert.Equal(LootBattleCategory.MiniBoss, NetherContextResolver.ResolveUnambiguousStageCategory(new[] { 3, 3 }));
        Assert.Equal(LootBattleCategory.MiniBoss, NetherContextResolver.ResolveUnambiguousStageCategory(new[] { 0, 3 }));
        Assert.Equal(LootBattleCategory.Unknown, NetherContextResolver.ResolveUnambiguousStageCategory(new[] { 1, 3 }));
        Assert.Equal(LootBattleCategory.Unknown, NetherContextResolver.ResolveUnambiguousStageCategory(Array.Empty<int>()));
        Assert.Equal(LootBattleCategory.Unknown, NetherContextResolver.ResolveUnambiguousStageCategory(new[] { 0, 0 }));
    }
}
