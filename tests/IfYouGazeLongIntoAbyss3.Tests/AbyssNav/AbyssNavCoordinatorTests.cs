using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public sealed class AbyssNavCoordinatorTests
{
    private static AbyssMapSnapshot MakeSimpleNether1Map(
        int floor = 91,
        double hp = 100.0,
        int erosion = 10,
        int usedTicket = 3,
        bool? canBoost = true,
        int? availablePlayCount = 5)
    {
        return new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            FloorLevel = floor,
            CurrentNodeKey = $"{floor}:1",
            Telemetry = new AbyssTelemetrySnapshot
            {
                FloorLevel = floor,
                ErosionPoint = erosion,
                MaxErosionPoint = 100,
                UsedTicket = usedTicket,
                EffectiveMultiplier = Math.Max(1, usedTicket),
                CanNetherBoost = canBoost,
                AvailablePlayCount = availablePlayCount,
                AliveCount = 4,
                MinAliveHpPercent = hp > 0 ? hp : null,
                MaxAliveHpPercent = hp > 0 ? hp : null,
                AvgAliveHpPercent = hp > 0 ? hp : null,
                NetherGold = 300,
                TreasureKey = 1,
                PartyMembers = new List<AbyssPartyMemberSnapshot>
                {
                    new() { PartyIndex = 0, CharacterId = 1, PartyPosition = 1, IsAlive = true, HpPercent = hp },
                    new() { PartyIndex = 1, CharacterId = 2, PartyPosition = 2, IsAlive = true, HpPercent = hp },
                    new() { PartyIndex = 2, CharacterId = 3, PartyPosition = 3, IsAlive = true, HpPercent = hp },
                    new() { PartyIndex = 3, CharacterId = 4, PartyPosition = 4, IsAlive = true, HpPercent = hp }
                }
            },
            Nodes =
            {
                new AbyssMapNodeSnapshot
                {
                    NodeKey = $"{floor}:1",
                    MapFloorId = 1,
                    FloorLevel = floor,
                    RawFloorType = (int)AbyssNodeType.Default,
                    NodeType = AbyssNodeType.Default,
                    IsCurrent = true,
                    NextKeys = { $"{floor + 1}:2" }
                },
                new AbyssMapNodeSnapshot
                {
                    NodeKey = $"{floor + 1}:2",
                    MapFloorId = 2,
                    FloorLevel = floor + 1,
                    RawFloorType = (int)AbyssNodeType.Battle,
                    NodeType = AbyssNodeType.Battle,
                    IsUnlocked = true
                }
            }
        };
    }

    [Fact]
    public void PopupRecovery_RequiresLiveNavigation_AndStopsOnPause()
    {
        var coordinator = new AbyssNavCoordinator();
        Assert.False(coordinator.CanRecoverPopups);
        coordinator.SetEnabled(true);
        Assert.True(coordinator.CanRecoverPopups);

        coordinator.ApplySettings(new AbyssNavSettingsPatch { CodePickerObserveOnly = true });
        Assert.False(coordinator.CanRecoverPopups);
        coordinator.SetEnabled(true);
        coordinator.Tick(new AbyssNavFrameInput { IsBattleActive = true });
        Assert.True(coordinator.CanRecoverPopups);

        coordinator.Tick(new AbyssNavFrameInput { ActivePopup = AbyssNavPopupKind.CodeSelectPopup });
        Assert.Equal(AbyssNavState.PausedNeedCodePicker, coordinator.State);
        Assert.False(coordinator.CanRecoverPopups);
        coordinator.ResumeCodePicker();
        Assert.True(coordinator.CanRecoverPopups);
        coordinator.Pause();
        Assert.False(coordinator.CanRecoverPopups);
    }

    [Fact]
    public void Tick_YieldsImmediatelyWhenSlOrBattleActive()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);

        AbyssNavCommand cmd = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.016f,
            IsInNetherMapScene = true,
            IsAbyssSlBusy = true,
            MapSnapshot = MakeSimpleNether1Map()
        });

        Assert.Equal(AbyssNavCommandKind.None, cmd.Kind);
        Assert.Equal(AbyssNavState.YieldingToSl, coordinator.State);
    }

    [Fact]
    public void Tick_PausesOnNether2()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);

        AbyssMapSnapshot map = MakeSimpleNether1Map();
        map.Mode = AbyssMode.Nether2;

        AbyssNavCommand cmd = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1.0f,
            IsInNetherMapScene = true,
            MapSnapshot = map
        });

        Assert.Equal(AbyssNavCommandKind.None, cmd.Kind);
        Assert.Equal(AbyssNavState.PausedUnsupportedMode, coordinator.State);
    }

    [Fact]
    public void Tick_PausesOnCodeSelectPopupWithDefaultPicker()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);

        AbyssNavCommand cmd = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.1f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeCandidateCount = 3,
            MapSnapshot = MakeSimpleNether1Map()
        });

        Assert.Equal(AbyssNavCommandKind.None, cmd.Kind);
        Assert.Equal(AbyssNavState.PausedNeedCodePicker, coordinator.State);
    }

    [Fact]
    public void Tick_CancelsSkipPopupAfterSettleTime()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);

        // Before settle time (0.45s) -> no command yet.
        AbyssNavCommand early = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.30f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.SkipPopup,
            MapSnapshot = MakeSimpleNether1Map()
        });
        Assert.Equal(AbyssNavCommandKind.None, early.Kind);

        // After settle time -> CancelSkipPopup.
        AbyssNavCommand ready = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.20f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.SkipPopup,
            MapSnapshot = MakeSimpleNether1Map()
        });
        Assert.Equal(AbyssNavCommandKind.CancelSkipPopup, ready.Kind);
    }

    [Fact]
    public void Tick_ContinueAndBoostPopups_ApplyTripleTicketPolicy()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        AbyssMapSnapshot map = MakeSimpleNether1Map(floor: 95, canBoost: true, availablePlayCount: 4);

        AbyssNavCommand cont = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.50f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.ContinueConfirmPopup,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmContinue, cont.Kind);
        Assert.Equal(3, cont.TargetTicketCount);

        // Boost popup obeys cooldown (0.55s) and settle (0.45s).
        AbyssNavCommand cooldownWait = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.30f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.BoostConfirmPopup,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.None, cooldownWait.Kind);

        AbyssNavCommand boost = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.30f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.BoostConfirmPopup,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmBoost, boost.Kind);
        Assert.Equal(3, boost.TargetTicketCount);
    }

    [Fact]
    public void Tick_PausesWhenNoFeasibleRoute()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);

        AbyssNavCommand cmd = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1.0f,
            IsInNetherMapScene = true,
            MapSnapshot = MakeSimpleNether1Map(erosion: 98)
        });

        Assert.Equal(AbyssNavCommandKind.None, cmd.Kind);
        Assert.Equal(AbyssNavState.PausedNoRoute, coordinator.State);
    }

    [Fact]
    public void Tick_ClicksPlannedNextNodeAndEnforcesCooldown()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        AbyssMapSnapshot map = MakeSimpleNether1Map();

        AbyssNavCommand first = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.1f,
            IsInNetherMapScene = true,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ClickMapNode, first.Kind);
        Assert.Equal("92:2", first.TargetNodeKey);
        Assert.Equal(AbyssNavState.Running, coordinator.State);

        // Immediately again within cooldown -> None.
        AbyssNavCommand blocked = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.4f,
            IsInNetherMapScene = true,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.None, blocked.Kind);

        // Past cooldown (0.4 + 0.2 >= 0.55) -> clicks again.
        AbyssNavCommand second = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.2f,
            IsInNetherMapScene = true,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ClickMapNode, second.Kind);
        Assert.Equal("92:2", second.TargetNodeKey);
    }

    [Fact]
    public void Tick_ShopPopup_BuysMatchedItemsAndClosesWhenDoneOrNonBoosted()
    {
        var rules = new AbyssSlRulesDocument
        {
            Nether1 =
            {
                new SlRule
                {
                    Id = "bag",
                    Enabled = true,
                    Scope = new SlRuleScope { FloorMin = 90, FloorMax = 100 },
                    Condition = new SlConditionNode
                    {
                        Type = SlConditionTypes.EquipmentBag,
                        Rarity = (int)LootRarity.SSR
                    }
                }
            }
        };

        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        AbyssMapSnapshot map = MakeSimpleNether1Map(usedTicket: 3);
        map.Nodes[0].NodeType = AbyssNodeType.Shop;
        map.Nodes[0].ShopItems.Add(new AbyssShopItemSnapshot
        {
            ShopContentId = 777,
            SlotIndex = 0,
            ContentType = 31,
            ContentId = 210221,
            IsEquipmentBag = true,
            Rarity = (int)LootRarity.SSR,
            Price = 150,
            Amount = 1
        });

        AbyssNavCommand buy = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.ShopPopup,
            ActivePopupShopItems = map.Nodes[0].ShopItems,
            MapSnapshot = map,
            SlRules = rules
        });
        Assert.Equal(AbyssNavCommandKind.BuyShopItem, buy.Kind);
        Assert.Equal(777, buy.ShopContentId);

        // Once sold out -> closes shop.
        map.Nodes[0].ShopItems[0].SoldOut = true;
        AbyssNavCommand close = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.ShopPopup,
            ActivePopupShopItems = map.Nodes[0].ShopItems,
            MapSnapshot = map,
            SlRules = rules
        });
        Assert.Equal(AbyssNavCommandKind.CloseShop, close.Kind);

        // Non-boosted (1x) -> closes shop immediately after settle without buying.
        map.Nodes[0].ShopItems[0].SoldOut = false;
        map.Telemetry!.UsedTicket = 1;
        map.Telemetry.EffectiveMultiplier = 1;
        AbyssNavCommand skipShop = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.ShopPopup,
            ActivePopupShopItems = map.Nodes[0].ShopItems,
            MapSnapshot = map,
            SlRules = rules
        });
        Assert.Equal(AbyssNavCommandKind.CloseShop, skipShop.Kind);
    }

    [Fact]
    public void BuildStatusSnapshot_UsesSettingsTelemetryAndLastPlan()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.ApplySettings(new AbyssNavSettingsPatch
        {
            Enabled = true,
            TripleTicketStartFloor = 100,
            EnableSmartTripleTicket = true,
            TargetFloorLimit = 110,
            HasTargetFloorLimit = true
        });

        AbyssMapSnapshot map = MakeSimpleNether1Map(floor: 95, hp: 70.0, erosion: 40, usedTicket: 3);
        coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.1f,
            IsInNetherMapScene = true,
            MapSnapshot = map
        });

        AbyssNavStatusSnapshot status = coordinator.BuildStatusSnapshot(map.Telemetry, map.Mode);
        Assert.True(status.Enabled);
        Assert.Equal(AbyssNavState.Running, status.State);
        Assert.Equal(AbyssMode.Nether1, status.ActiveMode);
        Assert.Equal(100, status.TripleTicketStartFloor);
        Assert.True(status.EnableSmartTripleTicket);
        Assert.Equal(110, status.TargetFloorLimit);
        Assert.Equal(95, status.FloorLevel);
        Assert.Equal(40, status.ErosionPoint);
        Assert.Equal(100, status.MaxErosionPoint);
        Assert.Equal(4, status.AliveCount);
        Assert.Equal(4, status.PartyMemberCount);
        Assert.Equal(70.0, status.MinAliveHpPercent);
        Assert.Equal(70.0, status.MaxAliveHpPercent);
        Assert.Equal(3, status.EffectiveMultiplier);
        Assert.True(status.HasFeasiblePlan);
        Assert.False(string.IsNullOrWhiteSpace(status.PlanSummary));
    }

    [Fact]
    public void Tick_RememberedPlanChoice_AppliesToRecoverPopupAfterMovingIntoNode()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);

        // Erosion 85 -> Recovery (92:2) -> 4 battles (must cleanse, not rest).
        var map = new AbyssMapSnapshot
        {
            Available = true,
            Mode = AbyssMode.Nether1,
            FloorLevel = 91,
            CurrentNodeKey = "91:1",
            Telemetry = new AbyssTelemetrySnapshot
            {
                FloorLevel = 91,
                ErosionPoint = 85,
                MaxErosionPoint = 100,
                AliveCount = 4,
                PartyMembers = new List<AbyssPartyMemberSnapshot>
                {
                    new() { PartyIndex = 0, CharacterId = 1, PartyPosition = 1, IsAlive = true, HpPercent = 100.0 },
                    new() { PartyIndex = 1, CharacterId = 2, PartyPosition = 2, IsAlive = true, HpPercent = 100.0 },
                    new() { PartyIndex = 2, CharacterId = 3, PartyPosition = 3, IsAlive = true, HpPercent = 100.0 },
                    new() { PartyIndex = 3, CharacterId = 4, PartyPosition = 4, IsAlive = true, HpPercent = 100.0 }
                }
            },
            Nodes =
            {
                new AbyssMapNodeSnapshot { NodeKey = "91:1", MapFloorId = 1, FloorLevel = 91, NodeType = AbyssNodeType.Default, IsCurrent = true, NextKeys = { "92:2" } },
                new AbyssMapNodeSnapshot { NodeKey = "92:2", MapFloorId = 2, FloorLevel = 92, NodeType = AbyssNodeType.Recovery, IsUnlocked = true, NextKeys = { "93:3" } },
                new AbyssMapNodeSnapshot { NodeKey = "93:3", MapFloorId = 3, FloorLevel = 93, NodeType = AbyssNodeType.Battle, NextKeys = { "94:4" } },
                new AbyssMapNodeSnapshot { NodeKey = "94:4", MapFloorId = 4, FloorLevel = 94, NodeType = AbyssNodeType.Battle, NextKeys = { "95:5" } },
                new AbyssMapNodeSnapshot { NodeKey = "95:5", MapFloorId = 5, FloorLevel = 95, NodeType = AbyssNodeType.Battle, NextKeys = { "96:6" } },
                new AbyssMapNodeSnapshot { NodeKey = "96:6", MapFloorId = 6, FloorLevel = 96, NodeType = AbyssNodeType.Battle }
            }
        };

        AbyssNavCommand move = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.1f,
            IsInNetherMapScene = true,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ClickMapNode, move.Kind);
        Assert.Equal("92:2", move.TargetNodeKey);

        // Player enters 92:2 and RecoverPopup opens.
        map.CurrentNodeKey = "92:2";
        map.FloorLevel = 92;
        map.Telemetry.FloorLevel = 92;
        map.Nodes[0].IsCurrent = false;
        map.Nodes[1].IsCurrent = true;

        AbyssNavCommand recover = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.RecoverPopup,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.SelectRecoveryChoice, recover.Kind);
        Assert.Equal("cleanse", recover.ChoiceKind);
    }

    [Fact]
    public void Tick_ContinuePauseLatchesUntilSettingsChangeOrReenabled()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        AbyssMapSnapshot map = MakeSimpleNether1Map(floor: 95, canBoost: false, availablePlayCount: 5);

        AbyssNavCommand first = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.5f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.ContinueConfirmPopup,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.None, first.Kind);
        Assert.Equal(AbyssNavState.PausedWaitingBoost, coordinator.State);

        // Stays latched even if popup closes momentarily.
        AbyssNavCommand latched = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1.0f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.None,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.None, latched.Kind);
        Assert.Equal(AbyssNavState.PausedWaitingBoost, coordinator.State);

        // Disabling smart triple ticket clears latch and proceeds with 1 ticket.
        coordinator.ApplySettings(new AbyssNavSettingsPatch { EnableSmartTripleTicket = false });
        AbyssNavCommand resumed = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.5f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.ContinueConfirmPopup,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmContinue, resumed.Kind);
        Assert.Equal(1, resumed.TargetTicketCount);
    }

    [Fact]
    public void NotifyCommandExecutionFailed_RestoresPendingBoostTicketCountForRetry()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        AbyssMapSnapshot map = MakeSimpleNether1Map(floor: 95, canBoost: true, availablePlayCount: 5);

        AbyssNavCommand cont = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.5f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.ContinueConfirmPopup,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmContinue, cont.Kind);
        Assert.Equal(3, cont.TargetTicketCount);

        AbyssNavCommand firstBoost = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.BoostConfirmPopup,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmBoost, firstBoost.Kind);
        Assert.Equal(3, firstBoost.TargetTicketCount);
        Assert.Null(coordinator.PendingTargetTicketCount);

        coordinator.NotifyCommandExecutionFailed(firstBoost);
        Assert.Equal(3, coordinator.PendingTargetTicketCount);

        AbyssNavCommand retryBoost = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.BoostConfirmPopup,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmBoost, retryBoost.Kind);
        Assert.Equal(3, retryBoost.TargetTicketCount);
        Assert.Null(coordinator.PendingTargetTicketCount);

        // If disabled, failure notification must not restore pending state.
        coordinator.SetEnabled(false);
        coordinator.NotifyCommandExecutionFailed(retryBoost);
        Assert.Null(coordinator.PendingTargetTicketCount);
    }
}
