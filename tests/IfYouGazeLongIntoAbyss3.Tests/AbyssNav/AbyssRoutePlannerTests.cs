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

    [Theory]
    [InlineData(95, 100)]
    [InlineData(99, 104)]
    [InlineData(100, 105)]
    [InlineData(150, 155)]
    public void Plan_Nether2_AllowsBattlesAtAndAbove100(int erosion, int expectedEnd)
    {
        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether2,
            CurrentNodeKey = "1:1",
            Telemetry = MakeTelemetry(erosion: erosion, maxErosion: null, usedTicket: 3),
            Nodes =
            {
                MakeNode(1, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "2:2"),
                MakeNode(2, 2, AbyssNodeType.BattleMiniBoss, isUnlocked: true)
            }
        };
        snapshot.Telemetry.PeakErosionPoint = erosion;

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot);
        Assert.True(plan.IsFeasible, plan.FailureReason);
        Assert.Equal(AbyssMode.Nether2, plan.Mode);
        Assert.Equal(3, plan.StrongScore);
        Assert.Equal(expectedEnd, plan.EndErosion);
        Assert.Equal(expectedEnd, Assert.Single(plan.NodeChoices).ProjectedErosion);
        Assert.True(double.IsFinite(plan.PathRisk));
        Assert.Equal(Math.Pow(35.0 / 100, 2), plan.PathRisk, 9);
    }

    [Fact]
    public void Plan_Nether2_AppliesModifiersAndPreservesSurvivalChecksAcrossEventTreasureAndRecovery()
    {
        var telemetry = MakeTelemetry(hp: 50, erosion: 120, maxErosion: 100);
        telemetry.HasResolvedErosionModifiers = true;
        telemetry.ErosionRiseDelta = 2;
        telemetry.ErosionFallDelta = -2;
        var eventNode = MakeNode(92, 2, AbyssNodeType.Event, isUnlocked: true, nextKeys: "93:3");
        eventNode.EventOptions.Add(new() { PartId = 1, TargetType1 = AbyssRoutePlanner.TargetTypeBattle });
        var snapshot = new AbyssMapSnapshot
        {
            Available = true, Mode = AbyssMode.Nether2, CurrentNodeKey = "91:1", Telemetry = telemetry,
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                eventNode,
                MakeNode(93, 3, AbyssNodeType.Treasure, nextKeys: "94:4"),
                MakeNode(94, 4, AbyssNodeType.Recovery)
            }
        };

        var plan = AbyssRoutePlanner.Plan(snapshot);
        Assert.True(plan.IsFeasible, plan.FailureReason);
        Assert.Equal(1, plan.StrongEnemyCount);
        Assert.Equal(new[] { 127, 209, 209 }, plan.NodeChoices.Select(c => c.ProjectedErosion));
        Assert.Equal("treasure_erosion", plan.NodeChoices[1].ChosenKind);
        Assert.Equal("rest", plan.NodeChoices[2].ChosenKind);
        Assert.Equal(80, plan.EndMinAliveHp);
        Assert.All(plan.NodeChoices, c => Assert.True(double.IsFinite(c.ProjectedRisk)));

        // Even with no erosion cap, a forced lethal event must stop navigation.
        eventNode.EventOptions[0].TargetType2 = AbyssRoutePlanner.TargetTypeDamage;
        eventNode.EventOptions[0].Param2 = 500;
        var unsafePlan = AbyssRoutePlanner.Plan(snapshot);
        Assert.False(unsafePlan.IsFeasible);
        Assert.DoesNotContain("侵蚀度满", unsafePlan.FailureReason);
    }

    [Fact]
    public void Plan_Nether2_UsesOwnShopRulesWhenComparingAltarAndShop()
    {
        var altar = MakeNode(92, 2, AbyssNodeType.Event, isUnlocked: true, nextKeys: "93:3");
        altar.EventOptions.AddRange(MakeGreedAltarOptions());
        var snapshot = new AbyssMapSnapshot
        {
            Available = true, Mode = AbyssMode.Nether2, CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(erosion: 130, maxErosion: null, usedTicket: 3, gold: 150),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                altar,
                MakeShopWithSsrBag(93, 3, 150)
            }
        };

        var rules = MakeSsrBagRules();
        var unmatched = AbyssRoutePlanner.Plan(snapshot, rules);
        Assert.Equal(1, unmatched.AltarFullSpendCount);
        Assert.Equal(0, unmatched.ShopMatchedBuyCount);

        rules.Nether2.Add(rules.Nether1[0].Clone());
        var matched = AbyssRoutePlanner.Plan(snapshot, rules);
        Assert.Equal(0, matched.AltarFullSpendCount);
        Assert.Equal(1, matched.ShopMatchedBuyCount);
        Assert.Equal(80013, matched.NodeChoices[0].OptionPartId);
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

    private static AbyssSlRulesDocument MakeSsrBagRules() => new()
    {
        Nether1 =
        {
            new SlRule
            {
                Id = "r-ssr-bag",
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

    private static List<AbyssEventOptionSnapshot> MakeGreedAltarOptions(bool spendSelectable = true) => new()
    {
        new()
        {
            PartId = 80011,
            SlotIndex = 0,
            SelectText = "【全投資】全コインを捧げる",
            TargetType1 = AbyssRoutePlanner.TargetTypeSubNetherGoldRatio,
            Param1 = 1000,
            IsSelectable = spendSelectable
        },
        new()
        {
            PartId = 80012,
            SlotIndex = 1,
            SelectText = "【半投資】半コインを捧げる",
            TargetType1 = AbyssRoutePlanner.TargetTypeSubNetherGoldRatio,
            Param1 = 500,
            ContentType = 160,
            Amount = 1,
            IsSelectable = spendSelectable
        },
        new()
        {
            PartId = 80013,
            SlotIndex = 2,
            SelectText = "【節約】立ち去る",
            IsSelectable = true
        }
    };

    private static AbyssMapNodeSnapshot MakeShopWithSsrBag(int floor, long id, int price, params string[] nextKeys)
    {
        var shop = MakeNode(floor, id, AbyssNodeType.Shop, pos: 0, isUnlocked: false, nextKeys: nextKeys);
        shop.ShopItems.Add(new AbyssShopItemSnapshot
        {
            ShopContentId = id * 100 + 1,
            SlotIndex = 0,
            ContentType = 31,
            ContentId = 210221,
            Rarity = (int)LootRarity.SSR,
            IsEquipmentBag = true,
            Price = price,
            Amount = 1
        });
        return shop;
    }

    [Fact]
    public void MapNodeType_UnifiesRouletteAndGreedAltarIntoEvent()
    {
        Assert.Equal(AbyssNodeType.Event, AbyssNavHelpers.MapNodeType(4));
        Assert.Equal(AbyssNodeType.Event, AbyssNavHelpers.MapNodeType(9));
        Assert.Equal(AbyssNodeType.Event, AbyssNavHelpers.MapNodeType(10));
        Assert.Equal(AbyssNodeType.Unknown, AbyssNavHelpers.MapNodeType(0));
        Assert.Equal(AbyssNodeType.Unknown, AbyssNavHelpers.MapNodeType(99));
    }

    [Fact]
    public void Plan_RouletteEvent_AlwaysLeavesAndNeverChallenges()
    {
        // Code roulette (80001 flagged IsRoulette + TargetType 15, 80002 leave)
        var codeRoulette = MakeNode(92, 2, AbyssNodeType.Event, isUnlocked: true);
        codeRoulette.EventOptions.Add(new AbyssEventOptionSnapshot
        {
            PartId = 80001,
            SlotIndex = 0,
            SelectText = "【挑戦】運を天に任せる",
            TargetType1 = AbyssRoutePlanner.TargetTypeToRoulette,
            Param1 = 1,
            IsRoulette = true,
            IsSelectable = true
        });
        codeRoulette.EventOptions.Add(new AbyssEventOptionSnapshot
        {
            PartId = 80002,
            SlotIndex = 1,
            SelectText = "【離脱】離脱する",
            IsSelectable = true
        });

        var codeSnapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 100),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                codeRoulette
            }
        };

        AbyssRoutePlan codePlan = AbyssRoutePlanner.Plan(codeSnapshot);
        Assert.True(codePlan.IsFeasible);
        Assert.Equal(80002, codePlan.NodeChoices.Single(c => c.NodeKey == "92:2").OptionPartId);

        AbyssEventOptionSnapshot? codeFallback = AbyssRoutePlanner.PickFallbackEventOption(codeRoulette.EventOptions, codeSnapshot.Telemetry);
        Assert.NotNull(codeFallback);
        Assert.Equal(80002, codeFallback!.PartId);

        // Coin roulette (80021 detected via TargetType 15 even when IsRoulette is false, 80022 leave)
        var coinRoulette = MakeNode(92, 3, AbyssNodeType.Event, isUnlocked: true);
        coinRoulette.EventOptions.Add(new AbyssEventOptionSnapshot
        {
            PartId = 80021,
            SlotIndex = 0,
            SelectText = "【挑戦】運を天に任せる",
            TargetType1 = AbyssRoutePlanner.TargetTypeToRoulette,
            Param1 = 2,
            IsRoulette = false,
            IsSelectable = true
        });
        coinRoulette.EventOptions.Add(new AbyssEventOptionSnapshot
        {
            PartId = 80022,
            SlotIndex = 1,
            SelectText = "【離脱】離脱する",
            IsSelectable = true
        });

        var coinSnapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 100),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:3"),
                coinRoulette
            }
        };

        AbyssRoutePlan coinPlan = AbyssRoutePlanner.Plan(coinSnapshot);
        Assert.True(coinPlan.IsFeasible);
        Assert.Equal(80022, coinPlan.NodeChoices.Single(c => c.NodeKey == "92:3").OptionPartId);

        AbyssEventOptionSnapshot? coinFallback = AbyssRoutePlanner.PickFallbackEventOption(coinRoulette.EventOptions, coinSnapshot.Telemetry);
        Assert.NotNull(coinFallback);
        Assert.Equal(80022, coinFallback!.PartId);
    }

    [Fact]
    public void Plan_GreedAltar_ProtectsSameBlockShop_UsingConservativeBattleGold()
    {
        var altar = MakeNode(92, 2, AbyssNodeType.Event, isUnlocked: true, nextKeys: "93:3");
        altar.EventOptions.AddRange(MakeGreedAltarOptions(spendSelectable: true));

        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 240),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                altar,
                MakeNode(93, 3, AbyssNodeType.Battle, nextKeys: "94:4"),
                MakeNode(94, 4, AbyssNodeType.Battle, nextKeys: "95:5"),
                MakeShopWithSsrBag(95, 5, 300)
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot, MakeSsrBagRules());
        Assert.True(plan.IsFeasible);
        Assert.Equal(80013, plan.NodeChoices.Single(c => c.NodeKey == "92:2").OptionPartId);
        Assert.Equal(1, plan.ShopMatchedBuyCount);
        Assert.Equal(1, plan.StrongScore);
        Assert.Equal(0, plan.AltarFullSpendCount);
    }

    [Fact]
    public void Plan_GreedAltar_ConservativeShortfall_SpendsAtAltarWhenShopUnreachable()
    {
        var altar = MakeNode(92, 2, AbyssNodeType.Event, isUnlocked: true, nextKeys: "93:3");
        altar.EventOptions.AddRange(MakeGreedAltarOptions(spendSelectable: true));

        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 220),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                altar,
                MakeNode(93, 3, AbyssNodeType.Battle, nextKeys: "94:4"),
                MakeNode(94, 4, AbyssNodeType.Battle, nextKeys: "95:5"),
                MakeShopWithSsrBag(95, 5, 300)
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot, MakeSsrBagRules());
        Assert.True(plan.IsFeasible);
        Assert.Equal(80011, plan.NodeChoices.Single(c => c.NodeKey == "92:2").OptionPartId);
        Assert.Equal(0, plan.ShopMatchedBuyCount);
        Assert.Equal(1, plan.AltarFullSpendCount);
    }

    [Fact]
    public void Plan_GreedAltar_LeavesBeforeShopAndFullSpendsAfterShop()
    {
        var altar1 = MakeNode(92, 2, AbyssNodeType.Event, isUnlocked: true, nextKeys: "93:3");
        altar1.EventOptions.AddRange(MakeGreedAltarOptions(spendSelectable: true));

        var altar2 = MakeNode(94, 4, AbyssNodeType.Event);
        altar2.EventOptions.AddRange(MakeGreedAltarOptions(spendSelectable: true));

        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 500),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                altar1,
                MakeShopWithSsrBag(93, 3, 300, "94:4"),
                altar2
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot, MakeSsrBagRules());
        Assert.True(plan.IsFeasible);
        Assert.Equal(80013, plan.NodeChoices.Single(c => c.NodeKey == "92:2").OptionPartId);
        Assert.Equal(80011, plan.NodeChoices.Single(c => c.NodeKey == "94:4").OptionPartId);
        Assert.Equal(1, plan.ShopMatchedBuyCount);
        Assert.Equal(1, plan.StrongScore);
        Assert.Equal(1, plan.AltarFullSpendCount);
    }

    [Fact]
    public void Plan_GreedAltar_SimulatedZeroGoldAfterShop_CannotFullSpendEvenIfSnapshotSelectable()
    {
        var shop = MakeShopWithSsrBag(92, 2, 300, "93:3");
        shop.IsUnlocked = true;

        var altar = MakeNode(93, 3, AbyssNodeType.Event);
        altar.EventOptions.AddRange(MakeGreedAltarOptions(spendSelectable: true));

        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 300),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                shop,
                altar
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot, MakeSsrBagRules());
        Assert.True(plan.IsFeasible);
        Assert.Equal(1, plan.ShopMatchedBuyCount);
        Assert.Equal(80013, plan.NodeChoices.Single(c => c.NodeKey == "93:3").OptionPartId);
        Assert.Equal(0, plan.AltarFullSpendCount);
    }

    [Fact]
    public void Plan_GreedAltar_SimulatedGoldEarnedFromBattle_AllowsFullSpendEvenIfSnapshotUnselectable()
    {
        var altar = MakeNode(93, 3, AbyssNodeType.Event);
        altar.EventOptions.AddRange(MakeGreedAltarOptions(spendSelectable: false));

        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 0),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                MakeNode(92, 2, AbyssNodeType.Battle, isUnlocked: true, nextKeys: "93:3"),
                altar
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot);
        Assert.True(plan.IsFeasible);
        Assert.Equal(80011, plan.NodeChoices.Single(c => c.NodeKey == "93:3").OptionPartId);
        Assert.Equal(1, plan.AltarFullSpendCount);
        Assert.Contains("全额献祭", plan.NodeChoices.Single(c => c.NodeKey == "93:3").Reason);
    }

    [Fact]
    public void Plan_GreedAltar_NeverSacrificesBattleForAltarAndNeverPicksHalfSpend()
    {
        var altarBranch = MakeNode(92, 2, AbyssNodeType.Event, pos: 0, isUnlocked: true);
        altarBranch.EventOptions.AddRange(MakeGreedAltarOptions(spendSelectable: true));

        var battleSnapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 200),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: new[] { "92:2", "92:3" }),
                altarBranch,
                MakeNode(92, 3, AbyssNodeType.Battle, pos: 1, isUnlocked: true)
            }
        };

        AbyssRoutePlan battlePlan = AbyssRoutePlanner.Plan(battleSnapshot);
        Assert.True(battlePlan.IsFeasible);
        Assert.Equal("92:3", battlePlan.PathNodeKeys[1]);
        Assert.Equal(0, battlePlan.AltarFullSpendCount);
        Assert.Equal(1, battlePlan.NormalBattleCount);

        // Zero gold -> half and full spend are both excluded, only leave chosen.
        var zeroGoldAltar = MakeNode(92, 4, AbyssNodeType.Event, isUnlocked: true);
        zeroGoldAltar.EventOptions.AddRange(MakeGreedAltarOptions(spendSelectable: false));
        var zeroGoldSnapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 0),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:4"),
                zeroGoldAltar
            }
        };
        AbyssRoutePlan zeroPlan = AbyssRoutePlanner.Plan(zeroGoldSnapshot);
        Assert.True(zeroPlan.IsFeasible);
        Assert.Equal(80013, zeroPlan.NodeChoices.Single(c => c.NodeKey == "92:4").OptionPartId);
        Assert.Equal(0, zeroPlan.AltarFullSpendCount);

        // Half spend + leave only (with 100g) -> never selects half spend (80012).
        var halfOnlyAltar = MakeNode(92, 5, AbyssNodeType.Event, isUnlocked: true);
        halfOnlyAltar.EventOptions.Add(new AbyssEventOptionSnapshot
        {
            PartId = 80012,
            SlotIndex = 0,
            SelectText = "【半投資】半コインを捧げる",
            TargetType1 = AbyssRoutePlanner.TargetTypeSubNetherGoldRatio,
            Param1 = 500,
            ContentType = 160,
            Amount = 1,
            IsSelectable = true
        });
        halfOnlyAltar.EventOptions.Add(new AbyssEventOptionSnapshot
        {
            PartId = 80013,
            SlotIndex = 1,
            SelectText = "【節約】立ち去る",
            IsSelectable = true
        });
        var halfSnapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 100),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:5"),
                halfOnlyAltar
            }
        };
        AbyssRoutePlan halfPlan = AbyssRoutePlanner.Plan(halfSnapshot);
        Assert.True(halfPlan.IsFeasible);
        Assert.Equal(80013, halfPlan.NodeChoices.Single(c => c.NodeKey == "92:5").OptionPartId);

        // Fallback on Altar prefers leave (80013) over full (80011) or half (80012).
        AbyssEventOptionSnapshot? fallback = AbyssRoutePlanner.PickFallbackEventOption(
            MakeGreedAltarOptions(spendSelectable: true),
            MakeTelemetry(usedTicket: 3, gold: 200));
        Assert.NotNull(fallback);
        Assert.Equal(80013, fallback!.PartId);
    }

    [Fact]
    public void Plan_DirectGoldEventAndBattleEvent_ContributeToShopAffordability()
    {
        var goldEvent = MakeNode(92, 2, AbyssNodeType.Event, isUnlocked: true, nextKeys: "93:3");
        goldEvent.EventOptions.Add(new AbyssEventOptionSnapshot
        {
            PartId = 11083,
            SlotIndex = 0,
            SelectText = "物資をよく調べる",
            ContentType = AbyssRoutePlanner.ContentTypeNetherGold,
            Amount = 100,
            IsSelectable = true
        });

        var battleEvent = MakeNode(93, 3, AbyssNodeType.Event, nextKeys: "94:4");
        battleEvent.EventOptions.Add(new AbyssEventOptionSnapshot
        {
            PartId = 31001,
            SlotIndex = 0,
            SelectText = "強敵に挑む",
            TargetType1 = AbyssRoutePlanner.TargetTypeBattle,
            IsSelectable = true
        });

        var snapshot = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            CurrentNodeKey = "91:1",
            Telemetry = MakeTelemetry(usedTicket: 3, gold: 170),
            Nodes =
            {
                MakeNode(91, 1, AbyssNodeType.Default, isCurrent: true, nextKeys: "92:2"),
                goldEvent,
                battleEvent,
                MakeShopWithSsrBag(94, 4, 300)
            }
        };

        AbyssRoutePlan plan = AbyssRoutePlanner.Plan(snapshot, MakeSsrBagRules());
        Assert.True(plan.IsFeasible);
        Assert.Equal(1, plan.ShopMatchedBuyCount);
        Assert.Equal(4, plan.StrongScore); // 1 battle event * 3 + 1 shop buy * 1
    }
}
