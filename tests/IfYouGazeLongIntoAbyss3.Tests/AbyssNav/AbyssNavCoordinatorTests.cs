using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Loot.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public sealed class AbyssNavCoordinatorTests
{
    [Fact]
    public void MissingSettings_KeepAutomationAndTripleTicketsOffUnlessExplicitlyEnabled()
    {
        var coordinator = new AbyssNavCoordinator();
        Assert.False(coordinator.Settings.Enabled);
        Assert.False(coordinator.Settings.EnableSmartTripleTicket);
        Assert.False(coordinator.Settings.CodePickerObserveOnly);
        Assert.Null(coordinator.Settings.TargetFloorLimit);
        Assert.Equal(90, coordinator.Settings.TripleTicketStartFloor);
        Assert.False(new AbyssNavStatusSnapshot().EnableSmartTripleTicket);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<AbyssNavSettings>("{}")!.EnableSmartTripleTicket);
        coordinator.ApplySettings(new AbyssNavSettingsPatch { EnableSmartTripleTicket = true });
        Assert.True(coordinator.Settings.EnableSmartTripleTicket);
    }

    private static AbyssMapSnapshot MakeSimpleMap(
        int floor = 91,
        double hp = 100.0,
        int erosion = 10,
        int usedTicket = 3,
        bool? canBoost = true,
        int? availablePlayCount = 5,
        AbyssMode mode = AbyssMode.Nether1)
    {
        return new AbyssMapSnapshot
        {
            Available = true,
            Mode = mode,
            FloorLevel = floor,
            CurrentNodeKey = $"{floor}:1",
            Telemetry = new AbyssTelemetrySnapshot
            {
                FloorLevel = floor,
                ErosionPoint = erosion,
                MaxErosionPoint = AbyssNavHelpers.ResolveMaxErosionPoint(mode),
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
    public void Tick_NetherResult_WaitsForNextAndResumesOnMap()
    {
        var coordinator = new AbyssNavCoordinator();
        var frame = new AbyssNavFrameInput
        {
            ActiveSceneName = "ExplorarionNetherResult",
            UnscaledDeltaTime = 1f,
            CanAdvanceNetherResult = true
        };
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        coordinator.SetEnabled(true);
        frame.CanAdvanceNetherResult = false;
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.CanAdvanceNetherResult = true;
        frame.UnscaledDeltaTime = 0.25f;
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        Assert.Equal(AbyssNavCommandKind.AdvanceNetherResult, coordinator.Tick(frame).Kind);
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);

        frame.ActiveSceneName = "Nether";
        frame.IsInNetherMapScene = true;
        frame.MapSnapshot = MakeSimpleMap();
        frame.UnscaledDeltaTime = 1f;
        Assert.Equal(AbyssNavCommandKind.ClickMapNode, coordinator.Tick(frame).Kind);
    }

    [Theory]
    [InlineData("ExplorarionNetherResult")]
    [InlineData("ExplorationNetherResult")]
    public void Tick_NetherResult_RespectsSlGuardAndBlockingPopup(string scene)
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1f,
            ActiveSceneName = scene,
            CanAdvanceNetherResult = true,
            IsAbyssSlBusy = true
        };
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.IsAbyssSlBusy = false;
        frame.IsGlobalGuardHandling = true;
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.IsGlobalGuardHandling = false;
        frame.ActivePopup = AbyssNavPopupKind.UnknownBlockingPopup;
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.ActivePopup = AbyssNavPopupKind.None;
        Assert.Equal(AbyssNavCommandKind.AdvanceNetherResult, coordinator.Tick(frame).Kind);
        frame.ActiveSceneName = "DisasterResult";
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
    }

    [Fact]
    public void Tick_FloorEventHint_ClosesOnlyTheEventResultBeforeMovingOn()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.25f,
            IsInNetherMapScene = true,
            MapSnapshot = MakeSimpleMap(),
            HintInstanceId = 42,
            ActivePopup = AbyssNavPopupKind.FloorEventHintBoxPopup
        };
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        Assert.Equal(AbyssNavCommandKind.DismissFloorEventHint, coordinator.Tick(frame).Kind);
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.UnscaledDeltaTime = 1f;
        frame.ActivePopup = AbyssNavPopupKind.None;
        Assert.Equal(AbyssNavCommandKind.ClickMapNode, coordinator.Tick(frame).Kind);
        frame.ActivePopup = AbyssNavPopupKind.HintBoxPopup;
        Assert.Equal(AbyssNavCommandKind.DismissPopup, coordinator.Tick(frame).Kind);
    }

    [Fact]
    public void Tick_Hint_LimitsAttemptsPerInstanceAndWaitsForNewHintToSettle()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1f,
            ActivePopup = AbyssNavPopupKind.FloorEventHintBoxPopup,
            HintInstanceId = 17,
            ActivePopupBlockingReason = "等待输入遮罩消失"
        };
        for (int i = 0; i < 5; i++)
            Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.ActivePopupBlockingReason = null;
        for (int i = 1; i <= 3; i++)
        {
            var cmd = coordinator.Tick(frame);
            Assert.Equal(AbyssNavCommandKind.DismissFloorEventHint, cmd.Kind);
            Assert.Equal(17, cmd.HintInstanceId);
            Assert.Equal(i, cmd.HintAttempt);
            coordinator.NotifyCommandExecutionFailed(cmd);
        }
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.HintInstanceId = 18;
        frame.UnscaledDeltaTime = 0.25f;
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        Assert.Equal(1, coordinator.Tick(frame).HintAttempt);
        frame.HintInstanceId = 0;
        frame.UnscaledDeltaTime = 1f;
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
    }

    [Fact]
    public void HintPolicy_RecognizesSingleCloseHintsWithoutDependingOnTextOrLayout()
    {
        const string type = "Project.Nether.NetherFloorEventHintBox.NetherFloorEventHintBoxPopup";
        const string name = "Popup_HintBoxNetherEvent(Clone)";
        const string close = "FullScreenCloseButton";
        Assert.True(AbyssHintPolicy.Matches("Nether", type, name, true, 1, close));
        Assert.True(AbyssHintPolicy.Matches("Nether", "Project.Outgame.HintBoxPopup", "Popup_HintBox", true, 1, close));
        Assert.True(AbyssHintPolicy.Matches("Nether", "Project.Nether.OtherHintBoxPopup", "Other", true, 1, close));
        Assert.True(AbyssHintPolicy.Matches("Nether", "Project.Nether.OtherPopup", "Popup_HintBoxReward", true, 1, close));
        Assert.False(AbyssHintPolicy.Matches("Home", type, name, true, 1, close));
        Assert.False(AbyssHintPolicy.Matches("Nether", type, name, false, 1, close));
        Assert.False(AbyssHintPolicy.Matches("Nether", type, name, true, 2, close));
        Assert.False(AbyssHintPolicy.Matches("Nether", type, name, true, 1, "Button_Confirm"));
        Assert.False(AbyssHintPolicy.Matches("Nether", "Project.Nether.ShopPopup", "Shop", true, 1, close));
        Assert.False(AbyssHintPolicy.Matches("Nether", "Project.ErrorPopup", name, true, 1, close));
    }

    [Theory]
    [InlineData(true, true, 1, AbyssHintTarget.CloseButton)]
    [InlineData(true, true, 2, AbyssHintTarget.TouchArea)]
    [InlineData(true, false, 2, AbyssHintTarget.CloseButton)]
    [InlineData(false, true, 1, AbyssHintTarget.TouchArea)]
    [InlineData(false, false, 2, AbyssHintTarget.None)]
    public void HintPolicy_UsesOnlyVerifiedTargets(bool close, bool verifiedTouch, int attempt, AbyssHintTarget target)
    {
        Assert.Equal(target, AbyssHintPolicy.ChooseTarget(close, verifiedTouch, attempt));
    }

    [Fact]
    public void Tick_ReturnItems_FillsInListOrderThenConfirmsAndResumesMap()
    {
        var coordinator = new AbyssNavCoordinator();
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1f,
            IsInNetherMapScene = true,
            MapSnapshot = MakeSimpleMap(),
            ActivePopup = AbyssNavPopupKind.ReturnItemSelectionPopup,
            ReturnItems = new(11, 3, Array.Empty<int>(), false)
        };
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        coordinator.SetEnabled(true);
        for (int i = 0; i < 3; i++)
        {
            // The send button can be enabled before all slots are filled.
            frame.ReturnItems = new(11, 3, Enumerable.Range(0, i).ToArray(), i > 0);
            var cmd = coordinator.Tick(frame);
            Assert.Equal(AbyssNavCommandKind.SelectReturnItem, cmd.Kind);
            Assert.Equal(i, cmd.OptionSlotIndex);
            frame.UnscaledDeltaTime = 0.1f;
            Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
            frame.UnscaledDeltaTime = 1f;
        }

        frame.ReturnItems = new(11, 3, new[] { 0, 1, 2 }, false);
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.ReturnItems = frame.ReturnItems with { CanConfirm = true };
        Assert.Equal(AbyssNavCommandKind.ConfirmReturnItems, coordinator.Tick(frame).Kind);
        frame.ActivePopup = AbyssNavPopupKind.None;
        frame.ReturnItems = null;
        Assert.Equal(AbyssNavCommandKind.ClickMapNode, coordinator.Tick(frame).Kind);
    }

    [Fact]
    public void Tick_ReturnItems_PreservesExistingSelectionAndSendsAllWhenSlotsExceedSupply()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1f,
            ActivePopup = AbyssNavPopupKind.ReturnItemSelectionPopup,
            ReturnItems = new(3, 5, new[] { 2, 0 }, true),
            IsGlobalGuardHandling = true
        };
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.IsGlobalGuardHandling = false;
        var cmd = coordinator.Tick(frame);
        Assert.Equal(AbyssNavCommandKind.SelectReturnItem, cmd.Kind);
        Assert.Equal(1, cmd.OptionSlotIndex);
        frame.ReturnItems = new(3, 5, new[] { 2, 0, 1 }, true);
        Assert.Equal(AbyssNavCommandKind.ConfirmReturnItems, coordinator.Tick(frame).Kind);
    }

    [Fact]
    public void Tick_ReturnItems_WaitsForValidListAndCapacityWithoutCancelling()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1f,
            ActivePopup = AbyssNavPopupKind.ReturnItemSelectionPopup
        };
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.ReturnItems = new(0, 3, Array.Empty<int>(), true);
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.ReturnItems = new(11, 0, Array.Empty<int>(), true);
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.ReturnItems = new(11, 2, new[] { 1, 1 }, true);
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.ReturnItems = new(11, 2, new[] { 1, 11 }, true);
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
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
            MapSnapshot = MakeSimpleMap()
        });

        Assert.Equal(AbyssNavCommandKind.None, cmd.Kind);
        Assert.Equal(AbyssNavState.YieldingToSl, coordinator.State);
    }

    [Theory]
    [InlineData(AbyssMode.Nether1, 10)]
    [InlineData(AbyssMode.Nether2, 120)]
    public void Tick_SharedNavigationSwitch_YieldsToSlAndResumesInBothModes(AbyssMode mode, int erosion)
    {
        var coordinator = new AbyssNavCoordinator();
        var map = MakeSimpleMap(erosion: erosion, mode: mode);
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1.0f,
            IsInNetherMapScene = true,
            MapSnapshot = map
        };

        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        coordinator.SetEnabled(true);
        frame.IsAbyssSlBusy = true;
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        Assert.Equal(AbyssNavState.YieldingToSl, coordinator.State);
        frame.IsAbyssSlBusy = false;
        var move = coordinator.Tick(frame);
        Assert.Equal(AbyssNavCommandKind.ClickMapNode, move.Kind);
        Assert.Equal("92:2", move.TargetNodeKey);
        Assert.Equal(mode, coordinator.LastPlan!.Mode);
        Assert.Equal(AbyssNavState.Running, coordinator.State);
        coordinator.SetEnabled(false);
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
    }

    [Theory]
    [InlineData(AbyssMode.Nether1, 90, true, 1)]
    [InlineData(AbyssMode.Nether1, 100, true, 3)]
    [InlineData(AbyssMode.Nether1, 100, false, 1)]
    [InlineData(AbyssMode.Nether2, 1, true, 3)]
    [InlineData(AbyssMode.Nether2, 10, false, 1)]
    [InlineData(AbyssMode.Nether2, 100, true, 3)]
    public void Tick_OnlyNether1UsesTripleStartFloor(AbyssMode mode, int floor, bool smart, int count)
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.ApplySettings(new AbyssNavSettingsPatch
        {
            Enabled = true, TripleTicketStartFloor = 100, EnableSmartTripleTicket = smart
        });
        var map = MakeSimpleMap(floor: floor, availablePlayCount: count, mode: mode);
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1, MapSnapshot = map, ActivePopup = AbyssNavPopupKind.ContinueConfirmPopup
        };
        var cont = coordinator.Tick(frame);
        Assert.Equal(AbyssNavCommandKind.ConfirmContinue, cont.Kind);
        Assert.Equal(count, cont.TargetTicketCount);
        frame.ActivePopup = AbyssNavPopupKind.BoostConfirmPopup;
        var boost = coordinator.Tick(frame);
        Assert.Equal(AbyssNavCommandKind.ConfirmBoost, boost.Kind);
        Assert.Equal(count, boost.TargetTicketCount);
    }

    [Theory]
    [InlineData(true, 2, null, AbyssNavState.PausedOutOfTickets)]
    [InlineData(false, 3, null, AbyssNavState.PausedWaitingBoost)]
    [InlineData(null, 3, null, AbyssNavState.PausedError)]
    [InlineData(true, 3, 10, AbyssNavState.PausedTargetFloorReached)]
    public void Tick_Nether2_PreservesTicketGuardsAndDoesNotBlockNether1(
        bool? canBoost, int plays, int? target, AbyssNavState pause)
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.ApplySettings(new AbyssNavSettingsPatch
        {
            Enabled = true, EnableSmartTripleTicket = true, HasTargetFloorLimit = true, TargetFloorLimit = target
        });
        var map = MakeSimpleMap(floor: 10, canBoost: canBoost, availablePlayCount: plays, mode: AbyssMode.Nether2);
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1, MapSnapshot = map, ActivePopup = AbyssNavPopupKind.ContinueConfirmPopup
        };
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        Assert.Equal(pause, coordinator.State);
        Assert.Null(coordinator.PendingTargetTicketCount);
        frame.MapSnapshot = MakeSimpleMap(floor: 1);
        Assert.Equal(1, coordinator.Tick(frame).TargetTicketCount);
    }

    [Fact]
    public void Tick_BoostPopup_DoesNotReuseTicketCountAcrossModesOrSwitchChanges()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.ApplySettings(new AbyssNavSettingsPatch { Enabled = true, EnableSmartTripleTicket = true });
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1, MapSnapshot = MakeSimpleMap(floor: 10),
            ActivePopup = AbyssNavPopupKind.ContinueConfirmPopup
        };
        Assert.Equal(1, coordinator.Tick(frame).TargetTicketCount);
        frame.MapSnapshot = MakeSimpleMap(floor: 10, mode: AbyssMode.Nether2);
        frame.ActivePopup = AbyssNavPopupKind.BoostConfirmPopup;
        Assert.Equal(3, coordinator.Tick(frame).TargetTicketCount);
        frame.ActivePopup = AbyssNavPopupKind.ContinueConfirmPopup;
        Assert.Equal(3, coordinator.Tick(frame).TargetTicketCount);
        coordinator.ApplySettings(new AbyssNavSettingsPatch { EnableSmartTripleTicket = false });
        frame.ActivePopup = AbyssNavPopupKind.BoostConfirmPopup;
        Assert.Equal(1, coordinator.Tick(frame).TargetTicketCount);
    }

    [Theory]
    [InlineData(AbyssMode.Nether1, false, null, 1)]
    [InlineData(AbyssMode.Nether1, true, null, null)]
    [InlineData(AbyssMode.Nether2, true, null, 3)]
    [InlineData(AbyssMode.Nether2, false, null, 1)]
    [InlineData(AbyssMode.Nether2, true, 30, null)]
    [InlineData(AbyssMode.Nether2, false, 30, null)]
    public void Tick_InitialBoostBeforeMap_RequiresFloorOnlyForApplicableLimits(
        AbyssMode mode, bool smart, int? limit, int? tickets)
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.ApplySettings(new AbyssNavSettingsPatch
        {
            Enabled = true, EnableSmartTripleTicket = smart, HasTargetFloorLimit = true, TargetFloorLimit = limit
        });
        var command = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1, ActivePopup = AbyssNavPopupKind.BoostConfirmPopup,
            MapSnapshot = new AbyssMapSnapshot
            {
                Mode = mode, Available = false,
                Telemetry = new AbyssTelemetrySnapshot { AvailablePlayCount = 3, CanNetherBoost = true }
            }
        });
        Assert.Equal(tickets.HasValue ? AbyssNavCommandKind.ConfirmBoost : AbyssNavCommandKind.None, command.Kind);
        Assert.Equal(tickets, command.TargetTicketCount);
        Assert.Equal(tickets.HasValue ? AbyssNavState.Running : AbyssNavState.PausedError, coordinator.State);
    }

    [Fact]
    public void Tick_Nether2_ChangingNether1StartFloorDoesNotReleaseTicketPause()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.ApplySettings(new AbyssNavSettingsPatch { Enabled = true, EnableSmartTripleTicket = true });
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1, ActivePopup = AbyssNavPopupKind.ContinueConfirmPopup,
            MapSnapshot = MakeSimpleMap(floor: 5, availablePlayCount: 2, mode: AbyssMode.Nether2)
        };
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        Assert.Equal(AbyssNavState.PausedOutOfTickets, coordinator.State);
        frame.MapSnapshot.Telemetry!.AvailablePlayCount = 3;
        coordinator.ApplySettings(new AbyssNavSettingsPatch { TripleTicketStartFloor = 100 });
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        Assert.Equal(AbyssNavState.PausedOutOfTickets, coordinator.State);
        coordinator.ApplySettings(new AbyssNavSettingsPatch { EnableSmartTripleTicket = false });
        Assert.Equal(1, coordinator.Tick(frame).TargetTicketCount);
    }

    [Fact]
    public void Tick_Nether2_HandlesHighErosionPopupFallbacksWithoutReusingNether1Choices()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        var first = MakeSimpleMap(erosion: 90);
        first.Nodes[1].NodeType = AbyssNodeType.Recovery;
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1, MapSnapshot = first, IsInNetherMapScene = true
        };
        Assert.Equal(AbyssNavCommandKind.ClickMapNode, coordinator.Tick(frame).Kind);
        Assert.Equal("cleanse", Assert.Single(coordinator.LastPlan!.NodeChoices).ChosenKind);

        var second = MakeSimpleMap(hp: 45, erosion: 120, mode: AbyssMode.Nether2);
        second.CurrentNodeKey = first.Nodes[1].NodeKey;
        frame.MapSnapshot = second;
        frame.ActivePopup = AbyssNavPopupKind.RecoverPopup;
        Assert.Equal("rest", coordinator.Tick(frame).ChoiceKind);
        Assert.Null(coordinator.LastPlan);

        frame.ActivePopup = AbyssNavPopupKind.EventPopup;
        frame.ActivePopupEventOptions = new List<AbyssEventOptionSnapshot>
        {
            new() { PartId = 80001, TargetType1 = AbyssRoutePlanner.TargetTypeToRoulette },
            new() { PartId = 80002, SlotIndex = 1 }
        };
        Assert.Equal(80002, coordinator.Tick(frame).OptionPartId);

        frame.ActivePopup = AbyssNavPopupKind.TreasurePopup;
        frame.ActivePopupEventOptions = new List<AbyssEventOptionSnapshot>
        {
            new() { PartId = 11, TargetType1 = AbyssRoutePlanner.TargetTypeDamage, Param1 = 800 },
            new() { PartId = 12, SlotIndex = 1, TargetType1 = AbyssRoutePlanner.TargetTypeErosion, Param1 = 80 }
        };
        Assert.Equal(12, coordinator.Tick(frame).OptionPartId);
    }

    [Theory]
    [InlineData(AbyssMode.Nether1, AbyssNavCommandKind.None)]
    [InlineData(AbyssMode.Nether2, AbyssNavCommandKind.DismissErosionNotification)]
    public void Tick_ErosionNotification_OnlyDismissesOnNether2Map(AbyssMode mode, AbyssNavCommandKind expected)
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1, ActivePopup = AbyssNavPopupKind.ErosionNotificationPopup,
            MapSnapshot = MakeSimpleMap(mode: mode)
        };
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.IsInNetherMapScene = true;
        Assert.Equal(expected, coordinator.Tick(frame).Kind);
    }

    [Theory]
    [InlineData(AbyssNavPopupKind.EventPopup)]
    [InlineData(AbyssNavPopupKind.TreasurePopup)]
    public void Tick_Nether2_ErosionCautionRequiresSuccessfulAutoChoiceAtSameNode(AbyssNavPopupKind choice)
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        var map = MakeSimpleMap(erosion: 98, mode: AbyssMode.Nether2);
        var frame = new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1, IsInNetherMapScene = true, MapSnapshot = map,
            ActivePopup = AbyssNavPopupKind.ErosionCautionPopup,
            ActivePopupEventOptions = new List<AbyssEventOptionSnapshot>
            {
                new() { PartId = 12, TargetType1 = AbyssRoutePlanner.TargetTypeErosion, Param1 = 10 }
            }
        };
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
        frame.ActivePopup = choice;
        var failed = coordinator.Tick(frame);
        Assert.Equal(12, failed.OptionPartId);
        coordinator.NotifyCommandExecutionFailed(failed);
        frame.ActivePopup = AbyssNavPopupKind.ErosionCautionPopup;
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);

        frame.ActivePopup = choice;
        Assert.Equal(12, coordinator.Tick(frame).OptionPartId);
        frame.ActivePopup = AbyssNavPopupKind.ErosionCautionPopup;
        map.CurrentNodeKey = map.Nodes[1].NodeKey;
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);

        frame.ActivePopup = choice;
        Assert.Equal(12, coordinator.Tick(frame).OptionPartId);
        frame.ActivePopup = AbyssNavPopupKind.ErosionCautionPopup;
        Assert.Equal(AbyssNavCommandKind.ConfirmErosionCaution, coordinator.Tick(frame).Kind);
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);

        frame.ActivePopupEventOptions[0].TargetType1 = AbyssRoutePlanner.TargetTypeHeal;
        frame.ActivePopup = choice;
        Assert.Equal(12, coordinator.Tick(frame).OptionPartId);
        frame.ActivePopup = AbyssNavPopupKind.ErosionCautionPopup;
        Assert.Equal(AbyssNavCommandKind.None, coordinator.Tick(frame).Kind);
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
            MapSnapshot = MakeSimpleMap()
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
            MapSnapshot = MakeSimpleMap()
        });
        Assert.Equal(AbyssNavCommandKind.None, early.Kind);

        // After settle time -> CancelSkipPopup.
        AbyssNavCommand ready = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.20f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.SkipPopup,
            MapSnapshot = MakeSimpleMap()
        });
        Assert.Equal(AbyssNavCommandKind.CancelSkipPopup, ready.Kind);
    }

    [Fact]
    public void Tick_ContinueAndBoostPopups_ApplyTripleTicketPolicy()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.ApplySettings(new AbyssNavSettingsPatch { Enabled = true, EnableSmartTripleTicket = true });
        AbyssMapSnapshot map = MakeSimpleMap(floor: 95, canBoost: true, availablePlayCount: 4);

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
            MapSnapshot = MakeSimpleMap(erosion: 98)
        });

        Assert.Equal(AbyssNavCommandKind.None, cmd.Kind);
        Assert.Equal(AbyssNavState.PausedNoRoute, coordinator.State);
    }

    [Fact]
    public void Tick_ClicksPlannedNextNodeAndEnforcesCooldown()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        AbyssMapSnapshot map = MakeSimpleMap();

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
        AbyssMapSnapshot map = MakeSimpleMap(usedTicket: 3);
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

        AbyssMapSnapshot map = MakeSimpleMap(floor: 95, hp: 70.0, erosion: 40, usedTicket: 3);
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
        coordinator.ApplySettings(new AbyssNavSettingsPatch { Enabled = true, EnableSmartTripleTicket = true });
        AbyssMapSnapshot map = MakeSimpleMap(floor: 95, canBoost: false, availablePlayCount: 5);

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
        coordinator.ApplySettings(new AbyssNavSettingsPatch { Enabled = true, EnableSmartTripleTicket = true });
        AbyssMapSnapshot map = MakeSimpleMap(floor: 95, canBoost: true, availablePlayCount: 5);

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

    [Fact]
    public void GlobalGuardHandling_PreservesNether2PendingErosionNodeKeyAndRouteState()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        AbyssMapSnapshot map = MakeSimpleMap(floor: 10, erosion: 98, mode: AbyssMode.Nether2);

        AbyssNavCommand pickEvent = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.EventPopup,
            ActivePopupEventOptions = new List<AbyssEventOptionSnapshot>
            {
                new() { PartId = 12, TargetType1 = AbyssRoutePlanner.TargetTypeErosion, Param1 = 10 }
            },
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.SelectEventOption, pickEvent.Kind);

        // Transient ErrorPopup / recommend pack handled by GlobalPopupGuard BEFORE caution arrives.
        AbyssNavCommand guarded = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.GlobalGuardManagedPopup,
            IsGlobalGuardHandling = true,
            ActivePopupBlockingReason = "异常恢复: 自动重试通信 (1/5)",
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.None, guarded.Kind);
        Assert.Equal("异常恢复: 自动重试通信 (1/5)", coordinator.StatusMessage);

        // Now NetherErosionCautionPopup arrives on the same Nether2 node -> MUST still be authorized!
        AbyssNavCommand caution = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.ErosionCautionPopup,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmErosionCaution, caution.Kind);
    }

    [Fact]
    public void ManualDecisionBlockingPopup_UsesSpecificReason_AndLatchErrorPauseBlocksUntilReenabled()
    {
        var coordinator = new AbyssNavCoordinator();
        coordinator.SetEnabled(true);
        AbyssMapSnapshot map = MakeSimpleMap(floor: 91);

        AbyssNavCommand manual = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.5f,
            IsInNetherMapScene = true,
            ActivePopup = AbyssNavPopupKind.ManualDecisionBlockingPopup,
            ActivePopupBlockingReason = "深渊阵亡结算弹窗，暂停等待人工处理",
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.None, manual.Kind);
        Assert.Equal("深渊阵亡结算弹窗，暂停等待人工处理", coordinator.StatusMessage);

        coordinator.LatchErrorPause("检测到维护弹窗，已安全暂停");
        Assert.Equal(AbyssNavState.PausedError, coordinator.State);

        AbyssNavCommand blocked = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1.0f,
            IsInNetherMapScene = true,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.None, blocked.Kind);
        Assert.Equal(AbyssNavState.PausedError, coordinator.State);
        Assert.Equal("检测到维护弹窗，已安全暂停", coordinator.StatusMessage);

        coordinator.SetEnabled(true);
        AbyssNavCommand resumed = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1.0f,
            IsInNetherMapScene = true,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.ClickMapNode, resumed.Kind);
    }
}
