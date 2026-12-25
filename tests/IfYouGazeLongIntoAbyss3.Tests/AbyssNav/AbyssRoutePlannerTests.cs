using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public sealed class AbyssRoutePlannerTests
{
    private static AbyssTelemetrySnapshot MakeTelemetry(
        double hp = 100.0,
        int erosion = 0,
        int? maxErosion = 100,
        int usedTicket = 1,
        int? gold = 0,
        int? keys = 0,
        bool has30024 = false,
        bool has40024 = false,
        bool isErosionAnomalous = false)
    {
        return new AbyssTelemetrySnapshot
        {
            FloorLevel = 91,
            ErosionPoint = erosion,
            MaxErosionPoint = maxErosion,
            IsErosionAnomalous = isErosionAnomalous,
            UsedTicket = usedTicket,
            EffectiveMultiplier = Math.Max(1, usedTicket),
            NetherGold = gold,
            TreasureKey = keys,
            HasErosionReduceCode30024 = has30024,
            HasErosionEnhanceCode40024 = has40024,
            AliveCount = hp > 0 ? 4 : 0,
            PartyMembers = new List<AbyssPartyMemberSnapshot>
            {
                new() { PartyIndex = 0, CharacterId = 1, PartyPosition = 1, IsAlive = hp > 0, HpPercent = hp },
                new() { PartyIndex = 1, CharacterId = 2, PartyPosition = 2, IsAlive = hp > 0, HpPercent = hp },
                new() { PartyIndex = 2, CharacterId = 3, PartyPosition = 3, IsAlive = hp > 0, HpPercent = hp },
                new() { PartyIndex = 3, CharacterId = 4, PartyPosition = 4, IsAlive = hp > 0, HpPercent = hp }
            }
        };
    }

    private static AbyssMapNodeSnapshot MakeNode(
        int floor,
        long id,
        AbyssNodeType type,
        int pos = 0,
        bool isCurrent = false,
        bool isUnlocked = false,
        params string[] nextKeys)
    {
        return new AbyssMapNodeSnapshot
        {
            NodeKey = AbyssNavHelpers.MakeNodeKey(floor, id),
            MapFloorId = id,
            FloorLevel = floor,
            FloorIndex = floor,
            FloorPosition = pos,
            RawFloorType = (int)type,
            NodeType = type,
            IsCurrent = isCurrent,
            IsUnlocked = isUnlocked,
            NextKeys = nextKeys.ToList()
        };
    }

    [Fact]
    public void Plan_Nether2_ReturnsUnsupportedInfeasible()
    {
        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether2,
            CurrentNodeKey = "1:1",
            Telemetry = MakeTelemetry(),
            Nodes = { MakeNode(1, 1, AbyssNodeType.Default, isCurrent: true) }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot);
        Assert.False(plan.IsFeasible);
        Assert.Equal(AbyssMode.Nether2, plan.Mode);
        Assert.Contains("第二深渊", plan.FailureReason);
    }

    [Fact]
    public void Plan_AnomalousErosion_ReturnsInfeasible()
    {
        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(erosion: 50, isErosionAnomalous: true),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Battle, isUnlocked: true)
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot);
        Assert.False(plan.IsFeasible);
        Assert.Contains("异常", plan.FailureReason);
    }

    [Fact]
    public void Plan_JointBranchLookahead_CleansesBeforeLongBattleChain()
    {
        // Erosion 85, HP 100. Recovery -> 4 battles (+5 each = +20).
        // If rest: 85 + 20 = 105 >= 100 (pruned!).
        // If cleanse: 85 - 30 = 55, then 55 + 20 = 75 (survives!).
        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(hp: 100.0, erosion: 85),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Recovery, isUnlocked: true, nextKeys: "93:3"),
                MakeNode(93, 3, AbyssNodeType.Battle, nextKeys: "94:4"),
                MakeNode(94, 4, AbyssNodeType.Battle, nextKeys: "95:5"),
                MakeNode(95, 5, AbyssNodeType.Battle, nextKeys: "96:6"),
                MakeNode(96, 6, AbyssNodeType.Battle)
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot);
        Assert.True(plan.IsFeasible);
        AbyssNodeChoicePlan recChoice = plan.NodeChoices.Single(c => c.NodeKey == "92:2");
        Assert.Equal("cleanse", recChoice.ChosenKind);
        Assert.Equal(75, plan.EndErosion);
        Assert.Equal(4, plan.NormalBattleCount);
    }

    [Fact]
    public void Plan_JointBranchLookahead_RestsBeforeLateDamageEvent()
    {
        // HP 30, erosion 10. Recovery -> Event dealing 50% damage.
        // If cleanse: 30 - 50 = -20 (pruned!).
        // If rest: 60 - 50 = 10 (survives!).
        var evtNode = MakeNode(93, 3, AbyssNodeType.Event);
        evtNode.EventOptions.Add(new AbyssEventOptionSnapshot
        {
            PartId = 101,
            SlotIndex = 0,
            TargetType1 = 2, // Damage
            Param1 = 500,    // 50%
            IsSelectable = true
        });

        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(hp: 30.0, erosion: 10),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Recovery, isUnlocked: true, nextKeys: "93:3"),
                evtNode
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot);
        Assert.True(plan.IsFeasible);
        AbyssNodeChoicePlan recChoice = plan.NodeChoices.Single(c => c.NodeKey == "92:2");
        Assert.Equal("rest", recChoice.ChosenKind);
        Assert.Equal(10.0, plan.EndMinAliveHp!.Value, 6);
    }

    [Fact]
    public void Plan_ErosionCodes30024And40024_ModifyDeltasAndCancelWhenBothPresent()
    {
        Assert.Equal((-5, +5), AbyssNavHelpers.ComputeErosionDeltas(has30024: true, has40024: false));
        Assert.Equal((+5, -5), AbyssNavHelpers.ComputeErosionDeltas(has30024: false, has40024: true));
        Assert.Equal((0, 0), AbyssNavHelpers.ComputeErosionDeltas(has30024: true, has40024: true));
        Assert.Equal((0, 0), AbyssNavHelpers.ComputeErosionDeltas(has30024: false, has40024: false));

        var snapshot30024 = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(erosion: 40, has30024: true),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Recovery, isUnlocked: true, nextKeys: "93:3"),
                MakeNode(93, 3, AbyssNodeType.Battle)
            }
        };
        AbyssRoutePlan plan30024 = AbyssRoutePlanner.Plan(snapshot30024);
        Assert.True(plan30024.IsFeasible);
        // Cleanse reduces 30+5=35 -> 5; Battle adds max(0, 5-5)=0 -> 5.
        Assert.Equal(5, plan30024.EndErosion);

        var snapshot40024 = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(erosion: 40, has40024: true),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Recovery, isUnlocked: true, nextKeys: "93:3"),
                MakeNode(93, 3, AbyssNodeType.Battle)
            }
        };
        AbyssRoutePlan plan40024 = AbyssRoutePlanner.Plan(snapshot40024);
        Assert.True(plan40024.IsFeasible);
        // Cleanse reduces 30-5=25 -> 15; Battle adds 5+5=10 -> 25.
        Assert.Equal(25, plan40024.EndErosion);

        var snapshotBoth = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(erosion: 40, has30024: true, has40024: true),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Recovery, isUnlocked: true, nextKeys: "93:3"),
                MakeNode(93, 3, AbyssNodeType.Battle)
            }
        };
        AbyssRoutePlan planBoth = AbyssRoutePlanner.Plan(snapshotBoth);
        Assert.True(planBoth.IsFeasible);
        // Both cancel: cleanse 30 -> 10; Battle +5 -> 15.
        Assert.Equal(15, planBoth.EndErosion);
    }

    [Fact]
    public void Plan_ScoresStrongShopAndNormalKeyedTreasureWithMultiShopGoldCarryOver()
    {
        var rules = new AbyssSlRulesDocument
        {
            Nether1 =
            {
                new SlRule
                {
                    Id = "r1",
                    Enabled = true,
                    Scope = new SlRuleScope { FloorMin = 90, FloorMax = 100 },
                    Condition = new SlConditionNode
                    {
                        Type = SlConditionTypes.EquipmentBag,
                        Rarity = (int)LootRarity.SSR,
                        RarityOp = SlRarityOperator.AtLeast
                    }
                }
            }
        };

        var shop1 = MakeNode(92, 2, AbyssNodeType.Shop, pos: 0, isUnlocked: true, nextKeys: "93:3");
        shop1.ShopItems.Add(new AbyssShopItemSnapshot { ShopContentId = 101, SlotIndex = 0, ContentType = 31, ContentId = 210221, Rarity = (int)LootRarity.SSR, IsEquipmentBag = true, Price = 200, Amount = 1 });
        shop1.ShopItems.Add(new AbyssShopItemSnapshot { ShopContentId = 102, SlotIndex = 1, ContentType = 160, ContentId = 30024, Rarity = (int)LootRarity.SSR, Price = 50, Amount = 1 });

        var shop2 = MakeNode(93, 3, AbyssNodeType.Shop, pos: 0, nextKeys: "94:4");
        shop2.ShopItems.Add(new AbyssShopItemSnapshot { ShopContentId = 201, SlotIndex = 0, ContentType = 31, ContentId = 210222, Rarity = (int)LootRarity.SSR, IsEquipmentBag = true, Price = 150, Amount = 1 });

        var treasure = MakeNode(94, 4, AbyssNodeType.Treasure, pos: 0, nextKeys: "95:5");
        var boss = MakeNode(95, 5, AbyssNodeType.BattleMiniBoss, pos: 0);

        // With 3x multiplier and 300 gold:
        // shop1 buys 101 (200 -> 100 left), shop2 cannot buy 201 (needs 150).
        // treasure uses key (+1 normalScore).
        // boss gives +3 strongScore.
        var snapshot3x = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 300, keys: 1),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                shop1,
                shop2,
                treasure,
                boss
            }
        };

        AbyssRoutePlan plan3x = AbyssRoutePlanner.Plan(snapshot3x, rules);
        Assert.True(plan3x.IsFeasible);
        Assert.Equal(3, plan3x.EffectiveMultiplier);
        Assert.Equal(1, plan3x.ShopMatchedBuyCount);
        Assert.Equal(4, plan3x.StrongScore); // 1 boss * 3 + 1 shop buy * 1
        Assert.Equal(1, plan3x.KeyedTreasureCount);
        Assert.Equal(1, plan3x.NormalScore); // 1 keyed treasure * 1
        Assert.Equal(new long[] { 101 }, plan3x.NodeChoices.Single(c => c.NodeKey == "92:2").ShopPurchaseIds);
        Assert.Empty(plan3x.NodeChoices.Single(c => c.NodeKey == "93:3").ShopPurchaseIds);
        Assert.Equal("treasure_key", plan3x.NodeChoices.Single(c => c.NodeKey == "94:4").ChosenKind);

        // With 1x multiplier: shop is skipped completely.
        snapshot3x.Telemetry = MakeTelemetry(usedTicket: 1, gold: 300, keys: 1);
        AbyssRoutePlan plan1x = AbyssRoutePlanner.Plan(snapshot3x, rules);
        Assert.True(plan1x.IsFeasible);
        Assert.Equal(0, plan1x.ShopMatchedBuyCount);
        Assert.Equal(1, plan1x.StrongScore); // 1 boss * 1
        Assert.Equal("pass", plan1x.NodeChoices.Single(c => c.NodeKey == "92:2").ChosenKind);
    }

    [Fact]
    public void Plan_UnkeyedTreasureGivesZeroNormalScore_PrefersNormalBattleOverUnkeyedTreasure()
    {
        // Branch A: unkeyed treasure (canonical fallback -80% HP or +80 erosion) -> NormalScore 0.
        // Branch B: normal battle -> NormalScore 3 (at 3x).
        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(hp: 100.0, erosion: 0, usedTicket: 3, keys: 0),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: new[] { "92:2", "92:3" }),
                MakeNode(92, 2, AbyssNodeType.Treasure, pos: 0, isUnlocked: true),
                MakeNode(92, 3, AbyssNodeType.Battle, pos: 1, isUnlocked: true)
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot);
        Assert.True(plan.IsFeasible);
        Assert.Equal("92:3", plan.PathNodeKeys[1]);
        Assert.Equal(3, plan.NormalScore);
        Assert.Equal(0, plan.KeyedTreasureCount);

        // Forced unkeyed treasure -> still feasible, NormalScore 0, chooses erosion (+80) over damage (-80% HP) because risk is lower at 100/0.
        var forced = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(hp: 100.0, erosion: 0, usedTicket: 3, keys: 0),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Treasure, pos: 0, isUnlocked: true)
            }
        };
        AbyssRoutePlan forcedPlan = AbyssRoutePlanner.Plan(forced);
        Assert.True(forcedPlan.IsFeasible);
        Assert.Equal(0, forcedPlan.NormalScore);
        Assert.Equal("treasure_erosion", forcedPlan.NodeChoices.Single().ChosenKind);
    }

    [Fact]
    public void Plan_NoSafePath_ReturnsInfeasible()
    {
        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(hp: 100.0, erosion: 95),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Battle, isUnlocked: true)
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot);
        Assert.False(plan.IsFeasible);
        Assert.NotNull(plan.FailureReason);
    }

    [Fact]
    public void EvaluateContinueTicketPolicy_CoversAllBranches()
    {
        // Target floor reached
        var targetReached = AbyssRoutePlanner.EvaluateContinueTicketPolicy(
            currentFloor: 100, tripleTicketStartFloor: 90, enableSmartTripleTicket: true,
            targetFloorLimit: 100, canNetherBoost: true, availablePlayCount: 10);
        Assert.False(targetReached.CanProceed);
        Assert.Equal(AbyssNavState.PausedTargetFloorReached, targetReached.PauseState);

        // Missing current floor
        var noFloor = AbyssRoutePlanner.EvaluateContinueTicketPolicy(
            currentFloor: null, tripleTicketStartFloor: 90, enableSmartTripleTicket: true,
            targetFloorLimit: null, canNetherBoost: true, availablePlayCount: 10);
        Assert.False(noFloor.CanProceed);
        Assert.Equal(AbyssNavState.PausedError, noFloor.PauseState);

        // Below start floor with >=1 ticket -> 1 ticket
        var belowStart = AbyssRoutePlanner.EvaluateContinueTicketPolicy(
            currentFloor: 89, tripleTicketStartFloor: 90, enableSmartTripleTicket: true,
            targetFloorLimit: null, canNetherBoost: false, availablePlayCount: 1);
        Assert.True(belowStart.CanProceed);
        Assert.Equal(1, belowStart.TargetTickets);

        // Below start floor with 0 tickets -> out of tickets
        var belowStartNoTicket = AbyssRoutePlanner.EvaluateContinueTicketPolicy(
            currentFloor: 89, tripleTicketStartFloor: 90, enableSmartTripleTicket: true,
            targetFloorLimit: null, canNetherBoost: true, availablePlayCount: 0);
        Assert.False(belowStartNoTicket.CanProceed);
        Assert.Equal(AbyssNavState.PausedOutOfTickets, belowStartNoTicket.PauseState);

        // At/above start floor, smart off -> 1 ticket
        var smartOff = AbyssRoutePlanner.EvaluateContinueTicketPolicy(
            currentFloor: 90, tripleTicketStartFloor: 90, enableSmartTripleTicket: false,
            targetFloorLimit: null, canNetherBoost: false, availablePlayCount: 1);
        Assert.True(smartOff.CanProceed);
        Assert.Equal(1, smartOff.TargetTickets);

        // At/above start floor, smart on, canNetherBoost null -> PausedError
        var boostUnknown = AbyssRoutePlanner.EvaluateContinueTicketPolicy(
            currentFloor: 90, tripleTicketStartFloor: 90, enableSmartTripleTicket: true,
            targetFloorLimit: null, canNetherBoost: null, availablePlayCount: 5);
        Assert.False(boostUnknown.CanProceed);
        Assert.Equal(AbyssNavState.PausedError, boostUnknown.PauseState);

        // At/above start floor, smart on, boost used -> PausedWaitingBoost
        var boostUsed = AbyssRoutePlanner.EvaluateContinueTicketPolicy(
            currentFloor: 95, tripleTicketStartFloor: 90, enableSmartTripleTicket: true,
            targetFloorLimit: null, canNetherBoost: false, availablePlayCount: 5);
        Assert.False(boostUsed.CanProceed);
        Assert.Equal(AbyssNavState.PausedWaitingBoost, boostUsed.PauseState);

        // At/above start floor, smart on, boost available, <3 tickets -> PausedOutOfTickets
        var fewTickets = AbyssRoutePlanner.EvaluateContinueTicketPolicy(
            currentFloor: 95, tripleTicketStartFloor: 90, enableSmartTripleTicket: true,
            targetFloorLimit: null, canNetherBoost: true, availablePlayCount: 2);
        Assert.False(fewTickets.CanProceed);
        Assert.Equal(AbyssNavState.PausedOutOfTickets, fewTickets.PauseState);

        // At/above start floor, smart on, boost available, >=3 tickets -> 3 tickets
        var tripleOk = AbyssRoutePlanner.EvaluateContinueTicketPolicy(
            currentFloor: 95, tripleTicketStartFloor: 90, enableSmartTripleTicket: true,
            targetFloorLimit: null, canNetherBoost: true, availablePlayCount: 3);
        Assert.True(tripleOk.CanProceed);
        Assert.Equal(3, tripleOk.TargetTickets);
    }

    [Fact]
    public void Plan_FallbackHelpers_PickSafeOptimalOptions()
    {
        var t = MakeTelemetry(hp: 30.0, erosion: 65);
        Assert.Equal("rest", AbyssRoutePlanner.PickFallbackRecoveryChoice(t));

        var tCleanse = MakeTelemetry(hp: 90.0, erosion: 50);
        Assert.Equal("cleanse", AbyssRoutePlanner.PickFallbackRecoveryChoice(tCleanse));

        var eventOpts = new List<AbyssEventOptionSnapshot>
        {
            new() { PartId = 1, SlotIndex = 0, TargetType1 = 3, Param1 = 20, IsSelectable = true },
            new() { PartId = 2, SlotIndex = 1, TargetType1 = 8, Param1 = 0, IsSelectable = true }
        };
        AbyssEventOptionSnapshot? pickedEvent = AbyssRoutePlanner.PickFallbackEventOption(eventOpts, MakeTelemetry(hp: 90.0, erosion: 20));
        Assert.NotNull(pickedEvent);
        Assert.Equal(2, pickedEvent!.PartId);

        var treasureOpts = new List<AbyssEventOptionSnapshot>
        {
            new() { PartId = 11, SlotIndex = 0, TargetType1 = 6, Param1 = 1, IsSelectable = true },
            new() { PartId = 12, SlotIndex = 1, TargetType1 = 2, Param1 = 800, IsSelectable = true }
        };
        AbyssEventOptionSnapshot? pickedWithKey = AbyssRoutePlanner.PickFallbackTreasureOption(treasureOpts, MakeTelemetry(hp: 100.0, erosion: 0, keys: 1));
        Assert.Equal(11, pickedWithKey!.PartId);

        AbyssEventOptionSnapshot? pickedNoKey = AbyssRoutePlanner.PickFallbackTreasureOption(treasureOpts, MakeTelemetry(hp: 100.0, erosion: 0, keys: 0));
        Assert.Equal(12, pickedNoKey!.PartId);
    }

    [Fact]
    public void ResolveMaxErosionAndAnomaly_DistinguishesNether1FixedCapAndNether2NoCap()
    {
        Assert.Equal(100, AbyssNavHelpers.Nether1MaxErosionPoint);
        Assert.Equal(100, AbyssNavHelpers.ResolveMaxErosionPoint(AbyssMode.Nether1));
        Assert.Null(AbyssNavHelpers.ResolveMaxErosionPoint(AbyssMode.Nether2));

        Assert.True(AbyssNavHelpers.IsErosionAnomalous(AbyssMode.Nether1, -1, 100));
        Assert.False(AbyssNavHelpers.IsErosionAnomalous(AbyssMode.Nether1, 0, 100));
        Assert.False(AbyssNavHelpers.IsErosionAnomalous(AbyssMode.Nether1, 50, 100));
        Assert.False(AbyssNavHelpers.IsErosionAnomalous(AbyssMode.Nether1, 100, 100));
        Assert.True(AbyssNavHelpers.IsErosionAnomalous(AbyssMode.Nether1, 101, 100));
        Assert.False(AbyssNavHelpers.IsErosionAnomalous(AbyssMode.Nether1, null, 100));

        Assert.True(AbyssNavHelpers.IsErosionAnomalous(AbyssMode.Nether2, -1, null));
        Assert.False(AbyssNavHelpers.IsErosionAnomalous(AbyssMode.Nether2, 0, null));
        Assert.False(AbyssNavHelpers.IsErosionAnomalous(AbyssMode.Nether2, 150, null));
        Assert.False(AbyssNavHelpers.IsErosionAnomalous(AbyssMode.Nether2, null, null));
    }

    [Fact]
    public void Plan_Nether1_UsesFixedMaxErosion100EvenIfTelemetryHasLowerMaxOrPeak()
    {
        var telemetryPeak80 = MakeTelemetry(hp: 100.0, erosion: 50, maxErosion: 80);
        telemetryPeak80.PeakErosionPoint = 80;
        var longChain = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = telemetryPeak80,
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Battle, isUnlocked: true, nextKeys: "93:3"),
                MakeNode(93, 3, AbyssNodeType.Battle, nextKeys: "94:4"),
                MakeNode(94, 4, AbyssNodeType.Battle, nextKeys: "95:5"),
                MakeNode(95, 5, AbyssNodeType.Battle, nextKeys: "96:6"),
                MakeNode(96, 6, AbyssNodeType.Battle, nextKeys: "97:7"),
                MakeNode(97, 7, AbyssNodeType.Battle)
            }
        };

        AbyssRoutePlan peakPlan = AbyssRoutePlanner.Plan(longChain);
        Assert.True(peakPlan.IsFeasible);
        Assert.Equal(80, peakPlan.EndErosion);

        var telemetryAtPeak = MakeTelemetry(hp: 100.0, erosion: 50, maxErosion: 50);
        telemetryAtPeak.PeakErosionPoint = 50;
        var singleBattle = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = telemetryAtPeak,
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Battle, isUnlocked: true)
            }
        };

        AbyssRoutePlan atPeakPlan = AbyssRoutePlanner.Plan(singleBattle);
        Assert.True(atPeakPlan.IsFeasible);
        Assert.Equal(55, atPeakPlan.EndErosion);

        var telemetryNearCap = MakeTelemetry(hp: 100.0, erosion: 95, maxErosion: 80);
        telemetryNearCap.PeakErosionPoint = 80;
        singleBattle.Telemetry = telemetryNearCap;

        AbyssRoutePlan capPlan = AbyssRoutePlanner.Plan(singleBattle);
        Assert.False(capPlan.IsFeasible);
    }
}
