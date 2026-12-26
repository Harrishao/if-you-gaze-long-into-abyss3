using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public sealed class AbyssNavCoordinatorCodePickerTests
{
    private sealed class StubCodePicker : IAbyssCodePicker
    {
        public Queue<AbyssCodePickDecision> SelectDecisions { get; } = new();
        public int PickCodeCalls { get; private set; }

        public AbyssCodePickDecision PickCode(AbyssCodePickContext context)
        {
            PickCodeCalls++;
            return SelectDecisions.Count > 0
                ? SelectDecisions.Dequeue()
                : AbyssCodePickDecision.Pause("No decision");
        }
    }

    private static AbyssMapSnapshot MakeMap(AbyssMode mode = AbyssMode.Nether1, int floor = 91, int erosion = 85)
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
                MaxErosionPoint = mode == AbyssMode.Nether1 ? 100 : null,
                AliveCount = 4,
                BlueNetCount = 5,
                HasBlue5ErosionSkill = true,
                ErosionRiseDelta = -10,
                ErosionFallDelta = 10,
                HasResolvedErosionModifiers = true,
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
                new AbyssMapNodeSnapshot { NodeKey = $"{floor}:1", MapFloorId = 1, FloorLevel = floor, NodeType = AbyssNodeType.Default, IsCurrent = true, NextKeys = { $"{floor + 1}:2" } },
                new AbyssMapNodeSnapshot { NodeKey = $"{floor + 1}:2", MapFloorId = 2, FloorLevel = floor + 1, NodeType = AbyssNodeType.Recovery, IsUnlocked = true, NextKeys = { $"{floor + 2}:3" } },
                new AbyssMapNodeSnapshot { NodeKey = $"{floor + 2}:3", MapFloorId = 3, FloorLevel = floor + 2, NodeType = AbyssNodeType.Battle }
            }
        };
    }

    private static AbyssCodeSelectPopupSnapshot MakeSelectSnapshot(
        AbyssMode mode = AbyssMode.Nether1,
        long codeId = 10002,
        long? selectedCodeId = null)
    {
        return new AbyssCodeSelectPopupSnapshot
        {
            PopupInstanceId = 1,
            Mode = mode,
            IsReady = true,
            CanReceive = true,
            SelectedCodeId = selectedCodeId,
            Candidates =
            {
                new AbyssCodeCandidateSnapshot { SlotIndex = 0, CodeId = codeId, IsInteractable = true, IsSelected = selectedCodeId == codeId }
            }
        };
    }

    [Fact]
    public void Nether2_AutoCodePickingWorksIndependently_WhileNavDisabledAndEnabled()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 110002,
            Reason = "nether2 pick",
            Summary = "picked 110002"
        });
        var coordinator = new AbyssNavCoordinator(picker);
        AbyssMapSnapshot map = MakeMap(AbyssMode.Nether2, erosion: 10);

        // Nav disabled -> still auto picks on Nether2!
        AbyssNavCommand cmd = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether2, 110002),
            MapSnapshot = map,
            InventorySignature = "n2-1"
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, cmd.Kind);
        Assert.Equal(110002, cmd.CodeId);
        Assert.Equal("picked 110002", coordinator.LastCodePickSummary);

        // Back on map with nav disabled -> Idle.
        AbyssNavCommand onMapDisabled = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.None,
            MapSnapshot = map,
            InventorySignature = "n2-1"
        });
        Assert.Equal(AbyssNavCommandKind.None, onMapDisabled.Kind);
        Assert.Equal(AbyssNavState.Idle, coordinator.State);
        Assert.Equal(AbyssCodeTransactionState.Idle, coordinator.CodeTransactionState);

        // Enable nav on Nether2 map -> PausedUnsupportedMode when back on map, yet code popup still runs!
        coordinator.SetEnabled(true);
        AbyssNavCommand mapPaused = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.None,
            MapSnapshot = map,
            InventorySignature = "n2-2"
        });
        Assert.Equal(AbyssNavCommandKind.None, mapPaused.Kind);
        Assert.Equal(AbyssNavState.PausedUnsupportedMode, coordinator.State);

        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Upgrade,
            SelectedIndex = 0,
            SelectedCodeId = 110003,
            Reason = "nether2 upgrade"
        });
        AbyssNavCommand codeDuringNavPaused = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether2, 110003, selectedCodeId: 110003),
            MapSnapshot = map,
            InventorySignature = "n2-2"
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmCodeReceive, codeDuringNavPaused.Kind);
        Assert.Equal(110003, codeDuringNavPaused.CodeId);
    }

    [Fact]
    public void Nether1_DecoupledCodePickerRunsWhenNavDisabled()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10002,
            Reason = "pick while nav off"
        });
        var coordinator = new AbyssNavCoordinator(picker);
        Assert.False(coordinator.Settings.Enabled);

        AbyssNavCommand cmd = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.1f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether1, 10002, selectedCodeId: 10002),
            MapSnapshot = MakeMap(AbyssMode.Nether1, erosion: 10),
            InventorySignature = "inv-1"
        });

        Assert.Equal(AbyssNavCommandKind.ConfirmCodeReceive, cmd.Kind);
        Assert.Equal(10002, cmd.CodeId);
    }

    [Fact]
    public void ManualPauseLock_BlocksCodePickingUntilResumeCodePickerOrSetEnabledTrue()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10002,
            Reason = "pick"
        });
        var coordinator = new AbyssNavCoordinator(picker);
        coordinator.Pause("user paused");

        AbyssNavCommand blocked = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether1, 10002, selectedCodeId: 10002),
            MapSnapshot = MakeMap(AbyssMode.Nether1, erosion: 10)
        });
        Assert.Equal(AbyssNavCommandKind.None, blocked.Kind);
        Assert.Equal(0, picker.PickCodeCalls);
        Assert.Equal(AbyssNavState.Idle, coordinator.State);

        coordinator.ResumeCodePicker();
        AbyssNavCommand resumed = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether1, 10002, selectedCodeId: 10002),
            MapSnapshot = MakeMap(AbyssMode.Nether1, erosion: 10),
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmCodeReceive, resumed.Kind);
        Assert.Equal(1, picker.PickCodeCalls);

        // Also test SetEnabled(true) clears manual pause lock.
        coordinator.Pause("paused again");
        coordinator.SetEnabled(true);
        AbyssNavCommand afterEnable = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.None,
            MapSnapshot = MakeMap(AbyssMode.Nether1, erosion: 10),
            InventorySignature = "changed"
        });
        // Previous transaction completes cleanly once unlocked (no longer stuck at manual lock).
        Assert.Equal(AbyssNavCommandKind.None, afterEnable.Kind);
        Assert.Equal(AbyssCodeTransactionState.Idle, coordinator.CodeTransactionState);
    }

    [Fact]
    public void UnknownBlockingPopup_BlocksBothCodePickingAndNav_WithoutChangingEnabled()
    {
        var picker = new StubCodePicker();
        var coordinator = new AbyssNavCoordinator(picker);
        coordinator.SetEnabled(true);

        AbyssNavCommand cmd = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 1.0f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.UnknownBlockingPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(),
            MapSnapshot = MakeMap(AbyssMode.Nether1, erosion: 10)
        });

        Assert.Equal(AbyssNavCommandKind.None, cmd.Kind);
        Assert.Equal("存在未识别顶层阻断弹窗，暂停自动操作", cmd.Reason);
        Assert.True(coordinator.Settings.Enabled);
        Assert.Equal(0, picker.PickCodeCalls);
    }

    [Fact]
    public void InventoryMutation_ClearsLastPlanAndRememberedChoices_AndSetsFlag()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 30024,
            Reason = "pick 30024",
            Summary = "picked 30024"
        });
        var coordinator = new AbyssNavCoordinator(picker);
        coordinator.SetEnabled(true);

        AbyssMapSnapshot map = MakeMap(AbyssMode.Nether1, floor: 91, erosion: 85);
        map.Telemetry!.HasResolvedErosionModifiers = false;
        map.Telemetry.ErosionRiseDelta = null;
        map.Telemetry.ErosionFallDelta = null;
        map.Telemetry.HasBlue5ErosionSkill = false;
        map.Telemetry.BlueNetCount = 0;
        map.Nodes[2].NextKeys.Add("94:4");
        map.Nodes.Add(new AbyssMapNodeSnapshot { NodeKey = "94:4", MapFloorId = 4, FloorLevel = 94, NodeType = AbyssNodeType.Battle, NextKeys = { "95:5" } });
        map.Nodes.Add(new AbyssMapNodeSnapshot { NodeKey = "95:5", MapFloorId = 5, FloorLevel = 95, NodeType = AbyssNodeType.Battle, NextKeys = { "96:6" } });
        map.Nodes.Add(new AbyssMapNodeSnapshot { NodeKey = "96:6", MapFloorId = 6, FloorLevel = 96, NodeType = AbyssNodeType.Battle });
        // Step 1: Plan route on map -> stores LastPlan and _rememberedChoices["92:2"] = "cleanse".
        AbyssNavCommand move = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.1f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            MapSnapshot = map,
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.ClickMapNode, move.Kind);
        Assert.NotNull(coordinator.LastPlan);
        Assert.Contains(coordinator.LastPlan!.NodeChoices, c => c.NodeKey == "92:2" && c.ChosenKind == "cleanse");
        Assert.False(coordinator.LastTickMutatedInventory);

        // Step 2: Grant code via select -> confirm -> result popup -> dismissed.
        AbyssNavCommand receive = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether1, 30024, selectedCodeId: 30024),
            MapSnapshot = map,
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmCodeReceive, receive.Kind);

        AbyssNavCommand dismiss = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeReceivedPopup,
            MapSnapshot = map,
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.DismissPopup, dismiss.Kind);

        AbyssNavCommand completed = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.None,
            MapSnapshot = map,
            InventorySignature = "inv-2"
        });
        Assert.Equal(AbyssNavCommandKind.None, completed.Kind);
        Assert.True(coordinator.LastTickMutatedInventory);
        Assert.Null(coordinator.LastPlan);

        // Flag resets on next tick.
        coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.1f,
            IsInNetherMapScene = false,
            CodePickerEnabled = true,
            MapSnapshot = map,
            InventorySignature = "inv-2"
        });
        Assert.False(coordinator.LastTickMutatedInventory);

        // Also verify _rememberedChoices["92:2"] was cleared:
        // Move to 92:2 with null Plan and low HP (30%) + low erosion (10) -> fallback picks "rest", NOT old remembered "cleanse"!
        map.CurrentNodeKey = "92:2";
        map.FloorLevel = 92;
        map.Telemetry!.FloorLevel = 92;
        map.Telemetry.ErosionPoint = 10;
        map.Telemetry.MinAliveHpPercent = 30.0;
        foreach (AbyssPartyMemberSnapshot m in map.Telemetry.PartyMembers)
        {
            m.HpPercent = 30.0;
        }
        map.Plan = null;

        AbyssNavCommand recover = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.RecoverPopup,
            MapSnapshot = map,
            InventorySignature = "inv-2"
        });
        Assert.Equal(AbyssNavCommandKind.SelectRecoveryChoice, recover.Kind);
        Assert.Equal("rest", recover.ChoiceKind);
    }

    [Fact]
    public void BuildStatusSnapshot_PopulatesNewCodePickerAndErosionFields()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10002,
            Reason = "pick reason",
            Summary = "Score=42.0"
        });
        var coordinator = new AbyssNavCoordinator(picker);
        AbyssMapSnapshot map = MakeMap(AbyssMode.Nether1, floor: 95, erosion: 40);

        coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether1, 10002),
            MapSnapshot = map,
            InventorySignature = "inv-1"
        });

        AbyssNavStatusSnapshot status = coordinator.BuildStatusSnapshot(map.Telemetry, map.Mode);
        Assert.True(status.CodePickerEnabled);
        Assert.Equal("WaitingForCardSelected", status.CodeTransactionState);
        Assert.Equal(5, status.BlueNetCount);
        Assert.True(status.HasBlue5ErosionSkill);
        Assert.Equal(-10, status.ErosionRiseDelta);
        Assert.Equal(10, status.ErosionFallDelta);
        Assert.True(status.HasResolvedErosionModifiers);
        Assert.Equal("Score=42.0", status.LastCodePickSummary);
    }

    [Fact]
    public void NotifyCommandExecutionFailed_ForwardsCodeCommandEvenWhenNavDisabled()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10002,
            Reason = "pick"
        });
        var coordinator = new AbyssNavCoordinator(picker);
        Assert.False(coordinator.Settings.Enabled);

        AbyssNavCommand select = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether1, 10002),
            MapSnapshot = MakeMap()
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, select.Kind);

        coordinator.NotifyCommandExecutionFailed(select);
        Assert.Equal(AbyssCodeTransactionState.SelectingCard, coordinator.CodeTransactionState);
    }

    [Theory]
    [InlineData(AbyssNavPopupKind.CodeReceivedPopup)]
    [InlineData(AbyssNavPopupKind.CodeReplaceCompletePopup)]
    [InlineData(AbyssNavPopupKind.CodeLevelUpPopup)]
    public void ResultPopups_DismissWhenCodePickerDisabledAndNavEnabled(AbyssNavPopupKind popup)
    {
        var coordinator = new AbyssNavCoordinator(new StubCodePicker());
        coordinator.SetEnabled(true);

        AbyssNavCommand cmd = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = false,
            ActivePopup = popup,
            MapSnapshot = MakeMap(AbyssMode.Nether1, erosion: 10)
        });

        Assert.Equal(AbyssNavCommandKind.DismissPopup, cmd.Kind);
    }

    [Fact]
    public void CodeTransactionPause_LatchesAcrossPopupCloseUntilResumeCodePicker()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(AbyssCodePickDecision.Pause("manual check needed"));
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10002,
            Reason = "pick after resume"
        });
        var coordinator = new AbyssNavCoordinator(picker);
        coordinator.SetEnabled(true);
        AbyssMapSnapshot map = MakeMap(AbyssMode.Nether1, erosion: 10);

        // 1. Code transaction pauses.
        AbyssNavCommand paused = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether1, 10002),
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.None, paused.Kind);
        Assert.Equal(AbyssNavState.PausedNeedCodePicker, coordinator.State);
        Assert.Equal(AbyssCodeTransactionState.Paused, coordinator.CodeTransactionState);
        Assert.Equal(1, picker.PickCodeCalls);

        // 2. Popup closed manually without calling ResumeCodePicker -> stays latched (does NOT resume nav!).
        AbyssNavCommand latchedOnMap = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.None,
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.None, latchedOnMap.Kind);
        Assert.Equal(AbyssNavState.PausedNeedCodePicker, coordinator.State);
        Assert.Equal(AbyssCodeTransactionState.Paused, coordinator.CodeTransactionState);

        // 3. New CodeSelectPopup while still unresumed -> stays paused, picker not called.
        AbyssNavCommand stillPaused = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether1, 10002),
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.None, stillPaused.Kind);
        Assert.Equal(AbyssNavState.PausedNeedCodePicker, coordinator.State);
        Assert.Equal(1, picker.PickCodeCalls);

        // 4. ResumeCodePicker clears latch and resumes transaction -> re-evaluates next popup cleanly.
        coordinator.ResumeCodePicker();
        AbyssNavCommand resumed = coordinator.Tick(new AbyssNavFrameInput
        {
            UnscaledDeltaTime = 0.6f,
            IsInNetherMapScene = true,
            CodePickerEnabled = true,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            CodeSelectSnapshot = MakeSelectSnapshot(AbyssMode.Nether1, 10002),
            MapSnapshot = map
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, resumed.Kind);
        Assert.Equal(10002, resumed.CodeId);
        Assert.Equal(2, picker.PickCodeCalls);
    }
}
