using IfYouGazeLongIntoAbyss3.AbyssNav.Core;
using IfYouGazeLongIntoAbyss3.Sl.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.AbyssNav;

public sealed class AbyssCodeTransactionStateMachineTests
{
    private sealed class StubCodePicker : IAbyssCodePicker
    {
        public Queue<AbyssCodePickDecision> SelectDecisions { get; } = new();
        public Queue<AbyssCodePickDecision> ReplaceDecisions { get; } = new();
        public int PickCodeCallCount { get; private set; }
        public int PickReplaceCallCount { get; private set; }
        public AbyssCodePickContext? LastPickContext { get; private set; }
        public AbyssCodeReplaceContext? LastReplaceContext { get; private set; }

        public AbyssCodePickDecision PickCode(AbyssCodePickContext context)
        {
            PickCodeCallCount++;
            LastPickContext = context;
            return SelectDecisions.Count > 0
                ? SelectDecisions.Dequeue()
                : AbyssCodePickDecision.Pause("No stubbed select decision");
        }

        public AbyssCodePickDecision PickReplaceTarget(AbyssCodeReplaceContext context)
        {
            PickReplaceCallCount++;
            LastReplaceContext = context;
            return ReplaceDecisions.Count > 0
                ? ReplaceDecisions.Dequeue()
                : AbyssCodePickDecision.Pause("No stubbed replace decision");
        }
    }

    private static AbyssCodeSelectPopupSnapshot MakeSelectSnapshot(
        long popupId = 1,
        int remainingReroll = 1,
        int rerollSeq = 0,
        long[]? candidateIds = null,
        long? selectedCodeId = null,
        bool isReady = true,
        bool isTouchGuardActive = false,
        bool canReceive = true,
        AbyssMode mode = AbyssMode.Nether1)
    {
        long[] ids = candidateIds ?? new long[] { 10001, 10002, 10003 };
        var snap = new AbyssCodeSelectPopupSnapshot
        {
            PopupInstanceId = popupId,
            Mode = mode,
            IsReady = isReady,
            IsTouchGuardActive = isTouchGuardActive,
            CanReceive = canReceive,
            CanReroll = remainingReroll > 0,
            RemainingReroll = remainingReroll,
            RerollSequence = rerollSeq,
            SelectedCodeId = selectedCodeId
        };

        for (int i = 0; i < ids.Length; i++)
        {
            snap.Candidates.Add(new AbyssCodeCandidateSnapshot
            {
                SlotIndex = i,
                CodeId = ids[i],
                IsInteractable = true,
                IsSelected = selectedCodeId == ids[i],
                Summary = $"code-{ids[i]}"
            });
        }

        return snap;
    }

    private static AbyssCodeReplaceListPopupSnapshot MakeReplaceListSnapshot(
        long afterCodeId = 20001,
        int currentTab = 0,
        int tabGroupTab = 0,
        long? selectedRemoveCodeId = null,
        bool canClickReplace = false,
        bool isReady = true,
        bool isReplaceMode = true,
        AbyssMode mode = AbyssMode.Nether1)
    {
        return new AbyssCodeReplaceListPopupSnapshot
        {
            PopupInstanceId = 10,
            Mode = mode,
            IsReady = isReady,
            IsReplaceMode = isReplaceMode,
            AfterCodeId = afterCodeId,
            AfterGrantLevel = 1,
            CanCancelReplace = false,
            AllowHappeningAsReplaceSource = false,
            CurrentTabIndex = currentTab,
            TabGroupCurrentIndex = tabGroupTab,
            SelectedRemoveCodeId = selectedRemoveCodeId,
            CanClickReplace = canClickReplace,
            OwnedCodes = new List<AbyssOwnedCodeSnapshot>
            {
                new() { CodeId = 10005, Level = 1, MaxLevel = 1, Category = 2, TabIndex = 1, ModelIndex = 3 }
            }
        };
    }

    [Fact]
    public void TwoStepSelect_WaitsSelectedCodeIdAndCooldownBeforeConfirmReceive()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 1,
            SelectedCodeId = 10002,
            Reason = "pick 10002",
            Summary = "best=10002"
        });
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.55f };

        // Step 1: Not ready / touch guard active -> Wait without calling picker.
        AbyssCodeTransactionResult waitGuard = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(isTouchGuardActive: true),
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.None, waitGuard.Command.Kind);
        Assert.Equal(AbyssCodeTransactionState.WaitingForSelectionReady, sm.State);
        Assert.Equal(0, picker.PickCodeCallCount);

        // Step 2: Ready -> calls picker, emits SelectCodeOption, moves to WaitingForCardSelected.
        AbyssCodeTransactionResult select = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(),
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, select.Command.Kind);
        Assert.Equal(10002, select.Command.CodeId);
        Assert.Equal(1, select.Command.OptionSlotIndex);
        Assert.Equal(AbyssCodeTransactionState.WaitingForCardSelected, sm.State);
        Assert.Equal("best=10002", sm.LastDecisionSummary);
        Assert.Equal("inv-1", sm.BaselineInventorySignature);
        Assert.Equal(10002, sm.PlannedCodeId);
        Assert.Equal(1, sm.PlannedSlotIndex);

        // Step 3: Card not selected yet even after cooldown -> still waits.
        AbyssCodeTransactionResult notSelected = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.6f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(selectedCodeId: 10001),
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.None, notSelected.Command.Kind);
        Assert.Equal(AbyssCodeTransactionState.WaitingForCardSelected, sm.State);

        // Step 4: Selected right away, re-reset cooldown via fresh emit? Check cooldown enforcement first:
        var picker2 = new StubCodePicker();
        picker2.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 1,
            SelectedCodeId = 10002,
            Reason = "pick 10002"
        });
        var sm2 = new AbyssCodeTransactionStateMachine(picker2) { ActionCooldownSeconds = 0.55f };
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, sm2.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.05f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(),
            InventorySignature = "inv-1"
        }).Command.Kind);

        AbyssCodeTransactionResult cooldownWait = sm2.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.30f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(selectedCodeId: 10002),
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.None, cooldownWait.Command.Kind);

        AbyssCodeTransactionResult receive = sm2.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.30f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(selectedCodeId: 10002),
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmCodeReceive, receive.Command.Kind);
        Assert.Equal(10002, receive.Command.CodeId);
        Assert.Equal(1, receive.Command.OptionSlotIndex);
        Assert.Equal(AbyssCodeTransactionState.WaitingForGrantResult, sm2.State);
    }

    [Fact]
    public void PreselectedCard_SkipsRedundantSelectTapAndEmitsConfirmReceive()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Upgrade,
            SelectedIndex = 2,
            SelectedCodeId = 10003,
            Reason = "upgrade 10003"
        });
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.55f };

        AbyssCodeTransactionResult res = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(selectedCodeId: 10003, canReceive: true),
            InventorySignature = "inv-a"
        });

        Assert.Equal(AbyssNavCommandKind.ConfirmCodeReceive, res.Command.Kind);
        Assert.Equal(10003, res.Command.CodeId);
        Assert.Equal(2, res.Command.OptionSlotIndex);
        Assert.Equal(AbyssCodeTransactionState.WaitingForGrantResult, sm.State);
    }

    [Fact]
    public void RerollFingerprint_IgnoresElapsedTimeAndAllowsIdenticalCandidateIdsWhenRefreshed()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(AbyssCodePickDecision.Reroll("bad roll"));
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10001,
            Reason = "pick after reroll"
        });
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.55f };
        long[] sameIds = { 10001, 10002, 10003 };

        AbyssCodeTransactionResult reroll = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 7, remainingReroll: 2, rerollSeq: 1, candidateIds: sameIds),
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.RerollCodeOptions, reroll.Command.Kind);
        Assert.Equal(AbyssCodeTransactionState.WaitingForRerollResult, sm.State);
        Assert.NotNull(sm.PendingRerollFingerprint);
        Assert.Equal(3, sm.PendingRerollFingerprint!.CandidateIds.Count);

        // Long elapsed time alone MUST NOT re-enter selection.
        AbyssCodeTransactionResult stillWaiting = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 10.0f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 7, remainingReroll: 2, rerollSeq: 1, candidateIds: sameIds),
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.None, stillWaiting.Command.Kind);
        Assert.Equal(AbyssCodeTransactionState.WaitingForRerollResult, sm.State);
        Assert.Equal(1, picker.PickCodeCallCount);

        // RemainingReroll decrements but touch guard still active -> still waits.
        AbyssCodeTransactionResult guarded = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 1.0f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 7, remainingReroll: 1, rerollSeq: 1, candidateIds: sameIds, isTouchGuardActive: true),
            InventorySignature = "inv-1"
        });
        Assert.Equal(AbyssNavCommandKind.None, guarded.Command.Kind);
        Assert.Equal(AbyssCodeTransactionState.WaitingForRerollResult, sm.State);

        // RemainingReroll decremented and ready, EVEN WITH IDENTICAL candidate IDs -> clears fingerprint & re-evaluates!
        AbyssCodeTransactionResult afterReroll = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 7, remainingReroll: 1, rerollSeq: 1, candidateIds: sameIds),
            InventorySignature = "inv-1"
        });
        Assert.Null(sm.PendingRerollFingerprint);
        Assert.Equal(2, picker.PickCodeCallCount);
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, afterReroll.Command.Kind);
        Assert.Equal(10001, afterReroll.Command.CodeId);
    }

    [Fact]
    public void RerollFingerprint_AlsoUnblocksOnRerollSequenceOrPopupInstanceIdChange()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(AbyssCodePickDecision.Reroll("rr1"));
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10001,
            Reason = "ok"
        });
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.1f };

        Assert.Equal(AbyssNavCommandKind.RerollCodeOptions, sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 1, remainingReroll: 1, rerollSeq: 0)
        }).Command.Kind);

        AbyssCodeTransactionResult bySeq = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 1, remainingReroll: 1, rerollSeq: 1)
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, bySeq.Command.Kind);

        // Now verify PopupInstanceId change unblocks reroll.
        picker.SelectDecisions.Enqueue(AbyssCodePickDecision.Reroll("rr2"));
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10001,
            Reason = "ok2"
        });
        var sm2 = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.1f };
        Assert.Equal(AbyssNavCommandKind.RerollCodeOptions, sm2.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 5, remainingReroll: 1, rerollSeq: 3)
        }).Command.Kind);

        AbyssCodeTransactionResult byPopupId = sm2.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 6, remainingReroll: 1, rerollSeq: 3)
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, byPopupId.Command.Kind);
    }

    [Fact]
    public void NoResultPopupCompletion_WaitsUntilInventorySignatureChanges()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10001,
            Reason = "pick"
        });
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.1f };

        sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(selectedCodeId: 10001),
            InventorySignature = "sig-v1"
        });
        Assert.Equal(AbyssCodeTransactionState.WaitingForGrantResult, sm.State);

        // Popup closed, signature unchanged -> MUST NOT complete prematurely.
        AbyssCodeTransactionResult unchanged = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.5f,
            ActivePopup = AbyssNavPopupKind.None,
            InventorySignature = "sig-v1"
        });
        Assert.False(unchanged.InventoryMutated);
        Assert.Equal(AbyssCodeTransactionState.WaitingForGrantResult, sm.State);

        // Signature changed -> completes cleanly with InventoryMutated = true and resets to Idle.
        AbyssCodeTransactionResult changed = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.None,
            InventorySignature = "sig-v2"
        });
        Assert.True(changed.InventoryMutated);
        Assert.Equal(AbyssCodeTransactionState.Idle, sm.State);
    }

    [Theory]
    [InlineData(AbyssNavPopupKind.CodeReceivedPopup)]
    [InlineData(AbyssNavPopupKind.CodeReplaceCompletePopup)]
    [InlineData(AbyssNavPopupKind.CodeLevelUpPopup)]
    public void ResultPopups_DismissAndCompleteWithInventoryMutated(AbyssNavPopupKind resultPopup)
    {
        var sm = new AbyssCodeTransactionStateMachine(new StubCodePicker()) { ActionCooldownSeconds = 0.1f };

        AbyssCodeTransactionResult dismiss = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = resultPopup
        });
        Assert.Equal(AbyssNavCommandKind.DismissPopup, dismiss.Command.Kind);
        Assert.Equal(AbyssCodeTransactionState.DismissingResult, sm.State);
        Assert.False(dismiss.InventoryMutated);

        AbyssCodeTransactionResult done = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.None
        });
        Assert.True(done.InventoryMutated);
        Assert.Equal(AbyssCodeTransactionState.Idle, sm.State);
    }

    [Fact]
    public void DirectGrantReplaceList_FromIdle_WaitsTabSync_SelectsTarget_ClicksReplace_HardChecksConfirm()
    {
        var picker = new StubCodePicker();
        picker.ReplaceDecisions.Enqueue(AbyssCodePickDecision.ReplaceTarget(
            afterCodeId: 20001,
            removeCodeId: 10005,
            removeTabIndex: 1,
            removeModelIndex: 3,
            reason: "replace 10005 with 20001"));
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.2f };

        // Enter directly from Idle on CodeReplaceListPopup (NO preceding CodeSelectPopup).
        AbyssCodeTransactionResult switchTab = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.3f,
            ActivePopup = AbyssNavPopupKind.CodeReplaceListPopup,
            ReplaceListSnapshot = MakeReplaceListSnapshot(afterCodeId: 20001, currentTab: 0, tabGroupTab: 0),
            InventorySignature = "inv-10"
        });
        Assert.Equal(1, picker.PickReplaceCallCount);
        Assert.Equal(AbyssNavCommandKind.SwitchReplaceTab, switchTab.Command.Kind);
        Assert.Equal(1, switchTab.Command.TabIndex);
        Assert.Equal(AbyssCodeTransactionState.SwitchingReplaceTab, sm.State);

        // Only CurrentTabIndex updated, TabGroupCurrentIndex still stale -> MUST NOT select thumbnail yet!
        AbyssCodeTransactionResult partialTab = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.3f,
            ActivePopup = AbyssNavPopupKind.CodeReplaceListPopup,
            ReplaceListSnapshot = MakeReplaceListSnapshot(afterCodeId: 20001, currentTab: 1, tabGroupTab: 0),
            InventorySignature = "inv-10"
        });
        Assert.Equal(AbyssNavCommandKind.SwitchReplaceTab, partialTab.Command.Kind);
        Assert.Equal(AbyssCodeTransactionState.SwitchingReplaceTab, sm.State);

        // Both tab indices synced -> emits SelectReplaceThumbnail.
        AbyssCodeTransactionResult selectThumb = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.3f,
            ActivePopup = AbyssNavPopupKind.CodeReplaceListPopup,
            ReplaceListSnapshot = MakeReplaceListSnapshot(afterCodeId: 20001, currentTab: 1, tabGroupTab: 1, selectedRemoveCodeId: null),
            InventorySignature = "inv-10"
        });
        Assert.Equal(AbyssNavCommandKind.SelectReplaceThumbnail, selectThumb.Command.Kind);
        Assert.Equal(10005, selectThumb.Command.RemoveCodeId);
        Assert.Equal(1, selectThumb.Command.TabIndex);
        Assert.Equal(3, selectThumb.Command.OptionSlotIndex);
        Assert.Equal(AbyssCodeTransactionState.SelectingReplaceTarget, sm.State);

        // Thumbnail selected and CanClickReplace -> emits ClickReplaceOnList.
        AbyssCodeTransactionResult clickReplace = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.3f,
            ActivePopup = AbyssNavPopupKind.CodeReplaceListPopup,
            ReplaceListSnapshot = MakeReplaceListSnapshot(afterCodeId: 20001, currentTab: 1, tabGroupTab: 1, selectedRemoveCodeId: 10005, canClickReplace: true),
            InventorySignature = "inv-10"
        });
        Assert.Equal(AbyssNavCommandKind.ClickReplaceOnList, clickReplace.Command.Kind);
        Assert.Equal(20001, clickReplace.Command.CodeId);
        Assert.Equal(10005, clickReplace.Command.RemoveCodeId);
        Assert.Equal(AbyssCodeTransactionState.WaitingForReplaceConfirm, sm.State);

        // Confirm popup matches exactly -> emits ConfirmCodeReplace.
        AbyssCodeTransactionResult confirm = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.3f,
            ActivePopup = AbyssNavPopupKind.CodeReplacePopup,
            ReplaceConfirmSnapshot = new AbyssCodeReplaceConfirmPopupSnapshot
            {
                PopupInstanceId = 99,
                Mode = AbyssMode.Nether1,
                IsReady = true,
                BeforeCodeId = 10005,
                AfterCodeId = 20001,
                CanConfirm = true
            },
            InventorySignature = "inv-10"
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmCodeReplace, confirm.Command.Kind);
        Assert.Equal(20001, confirm.Command.CodeId);
        Assert.Equal(10005, confirm.Command.RemoveCodeId);
        Assert.Equal(AbyssCodeTransactionState.WaitingForInventoryRefresh, sm.State);

        // No result popup, signature changes -> completes!
        AbyssCodeTransactionResult done = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.None,
            InventorySignature = "inv-11"
        });
        Assert.True(done.InventoryMutated);
        Assert.Equal(AbyssCodeTransactionState.Idle, sm.State);
    }

    [Theory]
    [InlineData(99999, 20001, AbyssMode.Nether1)]
    [InlineData(10005, 99999, AbyssMode.Nether1)]
    [InlineData(10005, 20001, AbyssMode.Nether2)]
    public void ReplaceConfirm_HardVerificationMismatch_ImmediatelyPausesAndNeverConfirms(
        long actualBeforeId,
        long actualAfterId,
        AbyssMode actualMode)
    {
        var picker = new StubCodePicker();
        picker.ReplaceDecisions.Enqueue(AbyssCodePickDecision.ReplaceTarget(
            afterCodeId: 20001,
            removeCodeId: 10005,
            removeTabIndex: 1,
            removeModelIndex: 3,
            reason: "replace"));
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.0f };

        sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeReplaceListPopup,
            ReplaceListSnapshot = MakeReplaceListSnapshot(
                afterCodeId: 20001,
                currentTab: 1,
                tabGroupTab: 1,
                selectedRemoveCodeId: 10005,
                canClickReplace: true,
                mode: AbyssMode.Nether1)
        });
        Assert.Equal(AbyssCodeTransactionState.WaitingForReplaceConfirm, sm.State);

        AbyssCodeTransactionResult mismatch = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeReplacePopup,
            ReplaceConfirmSnapshot = new AbyssCodeReplaceConfirmPopupSnapshot
            {
                PopupInstanceId = 55,
                Mode = actualMode,
                IsReady = true,
                BeforeCodeId = actualBeforeId,
                AfterCodeId = actualAfterId,
                CanConfirm = true
            }
        });

        Assert.True(mismatch.IsPaused);
        Assert.Equal(AbyssNavCommandKind.None, mismatch.Command.Kind);
        Assert.Equal(AbyssCodeTransactionState.Paused, sm.State);
        Assert.False(string.IsNullOrWhiteSpace(mismatch.PauseReason));
    }

    [Fact]
    public void NotifyCommandExecutionFailed_RetriesThenPausesAfterMaxRetries()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10001,
            Reason = "pick"
        });
        var sm = new AbyssCodeTransactionStateMachine(picker)
        {
            ActionCooldownSeconds = 0.1f,
            MaxRetries = 3
        };

        AbyssCodeTransactionResult first = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot()
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, first.Command.Kind);

        sm.NotifyCommandExecutionFailed(first.Command);
        Assert.Equal(1, sm.RetryCount);
        Assert.Equal(AbyssCodeTransactionState.SelectingCard, sm.State);

        AbyssCodeTransactionResult retry1 = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot()
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, retry1.Command.Kind);

        sm.NotifyCommandExecutionFailed(retry1.Command);
        Assert.Equal(2, sm.RetryCount);
        Assert.Equal(AbyssCodeTransactionState.SelectingCard, sm.State);

        sm.NotifyCommandExecutionFailed(retry1.Command);
        Assert.Equal(3, sm.RetryCount);
        Assert.Equal(AbyssCodeTransactionState.Paused, sm.State);

        sm.Resume();
        Assert.Equal(0, sm.RetryCount);
        Assert.Equal(AbyssCodeTransactionState.Idle, sm.State);
    }

    [Fact]
    public void DeclinePath_ClosesWithoutFalselyMarkingInventoryMutated()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(AbyssCodePickDecision.Decline("low score"));
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.1f };

        AbyssCodeTransactionResult decline = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(),
            InventorySignature = "inv-same"
        });
        Assert.Equal(AbyssNavCommandKind.DeclineCodeSelect, decline.Command.Kind);
        Assert.Equal(AbyssCodeTransactionState.Declining, sm.State);

        AbyssCodeTransactionResult closed = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.None,
            InventorySignature = "inv-same"
        });
        Assert.False(closed.InventoryMutated);
        Assert.Equal(AbyssCodeTransactionState.Idle, sm.State);
    }

    [Fact]
    public void ReplaceList_ReconcilesStaleIndicesFromOwnedCodesWithoutRepicking()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(AbyssCodePickDecision.Replace(
            index: 0,
            codeId: 20001,
            removeCodeId: 10005,
            removeTabIndex: 0,
            removeModelIndex: 0,
            reason: "replace from select popup"));
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.0f };

        // Plan created during CodeSelectPopup with stale/default (0, 0) tab/model indices.
        AbyssCodeTransactionResult receive = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(candidateIds: new long[] { 20001 }, selectedCodeId: 20001)
        });
        Assert.Equal(AbyssNavCommandKind.ConfirmCodeReceive, receive.Command.Kind);
        Assert.Equal(0, sm.PlannedRemoveTabIndex);
        Assert.Equal(0, sm.PlannedRemoveModelIndex);

        // Live ReplaceListPopup exposes 10005 at (TabIndex=1, ModelIndex=3).
        AbyssCodeTransactionResult switchTab = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeReplaceListPopup,
            ReplaceListSnapshot = MakeReplaceListSnapshot(afterCodeId: 20001, currentTab: 0, tabGroupTab: 0)
        });
        Assert.Equal(0, picker.PickReplaceCallCount);
        Assert.Equal(1, sm.PlannedRemoveTabIndex);
        Assert.Equal(3, sm.PlannedRemoveModelIndex);
        Assert.Equal(AbyssNavCommandKind.SwitchReplaceTab, switchTab.Command.Kind);
        Assert.Equal(1, switchTab.Command.TabIndex);

        AbyssCodeTransactionResult selectThumb = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeReplaceListPopup,
            ReplaceListSnapshot = MakeReplaceListSnapshot(afterCodeId: 20001, currentTab: 1, tabGroupTab: 1)
        });
        Assert.Equal(AbyssNavCommandKind.SelectReplaceThumbnail, selectThumb.Command.Kind);
        Assert.Equal(10005, selectThumb.Command.RemoveCodeId);
        Assert.Equal(1, selectThumb.Command.TabIndex);
        Assert.Equal(3, selectThumb.Command.OptionSlotIndex);
    }

    [Theory]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, true, true)]
    public void ReplaceList_RepicksWhenPlannedRemoveTargetMissingOrIneligible(
        bool present,
        bool canRemove,
        bool isInteractable,
        bool isHappeningDisallowed)
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(AbyssCodePickDecision.Replace(
            index: 0,
            codeId: 20001,
            removeCodeId: 10005,
            removeTabIndex: 1,
            removeModelIndex: 3,
            reason: "initial replace"));
        picker.ReplaceDecisions.Enqueue(AbyssCodePickDecision.ReplaceTarget(
            afterCodeId: 20001,
            removeCodeId: 10008,
            removeTabIndex: 2,
            removeModelIndex: 4,
            reason: "repicked target"));
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.0f };

        sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(candidateIds: new long[] { 20001 }, selectedCodeId: 20001)
        });

        AbyssCodeReplaceListPopupSnapshot listSnap = MakeReplaceListSnapshot(afterCodeId: 20001, currentTab: 0, tabGroupTab: 0);
        listSnap.AllowHappeningAsReplaceSource = false;
        listSnap.OwnedCodes.Clear();
        if (present)
        {
            listSnap.OwnedCodes.Add(new AbyssOwnedCodeSnapshot
            {
                CodeId = 10005,
                TabIndex = 1,
                ModelIndex = 3,
                CanRemoveOnReplace = canRemove,
                IsInteractable = isInteractable,
                IsHappening = isHappeningDisallowed
            });
        }
        listSnap.OwnedCodes.Add(new AbyssOwnedCodeSnapshot
        {
            CodeId = 10008,
            TabIndex = 2,
            ModelIndex = 4,
            CanRemoveOnReplace = true,
            IsInteractable = true
        });

        AbyssCodeTransactionResult res = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.1f,
            ActivePopup = AbyssNavPopupKind.CodeReplaceListPopup,
            ReplaceListSnapshot = listSnap
        });

        Assert.Equal(1, picker.PickReplaceCallCount);
        Assert.Equal(10008, sm.PlannedRemoveCodeId);
        Assert.Equal(2, sm.PlannedRemoveTabIndex);
        Assert.Equal(4, sm.PlannedRemoveModelIndex);
        Assert.Equal(AbyssNavCommandKind.SwitchReplaceTab, res.Command.Kind);
        Assert.Equal(2, res.Command.TabIndex);
    }

    [Fact]
    public void WaitingForCardSelected_ExternalRerollWithNewCandidatesAndDecrementedRemainingReroll_ClearsStalePlanAndSelectsNewBest()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 1,
            SelectedCodeId = 10002,
            Reason = "initial pick"
        });
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 2,
            SelectedCodeId = 20003,
            Reason = "pick after external reroll"
        });
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.1f };

        AbyssCodeTransactionResult initial = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(
                popupId: 1,
                remainingReroll: 2,
                rerollSeq: 0,
                candidateIds: new long[] { 10001, 10002, 10003 })
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, initial.Command.Kind);
        Assert.Equal(10002, initial.Command.CodeId);
        Assert.Equal(AbyssCodeTransactionState.WaitingForCardSelected, sm.State);

        AbyssCodeTransactionResult afterReroll = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(
                popupId: 1,
                remainingReroll: 1,
                rerollSeq: 0,
                candidateIds: new long[] { 20001, 20002, 20003 })
        });
        Assert.Equal(2, picker.PickCodeCallCount);
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, afterReroll.Command.Kind);
        Assert.Equal(20003, afterReroll.Command.CodeId);
        Assert.Equal(2, afterReroll.Command.OptionSlotIndex);
        Assert.Equal(20003, sm.PlannedCodeId);
        Assert.Equal(2, sm.PlannedSlotIndex);
        Assert.Equal(AbyssCodeTransactionState.WaitingForCardSelected, sm.State);
    }

    [Fact]
    public void WaitingForCardSelected_RerollSequenceChangeWithIdenticalCandidateIds_TriggersFreshReevaluation()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 1,
            SelectedCodeId = 10002,
            Reason = "initial pick"
        });
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 0,
            SelectedCodeId = 10001,
            Reason = "repick on reroll sequence change"
        });
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.1f };
        long[] sameIds = { 10001, 10002, 10003 };

        AbyssCodeTransactionResult initial = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 3, remainingReroll: 1, rerollSeq: 0, candidateIds: sameIds)
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, initial.Command.Kind);
        Assert.Equal(10002, initial.Command.CodeId);
        Assert.Equal(AbyssCodeTransactionState.WaitingForCardSelected, sm.State);

        AbyssCodeTransactionResult afterSeqChange = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 3, remainingReroll: 1, rerollSeq: 1, candidateIds: sameIds)
        });
        Assert.Equal(2, picker.PickCodeCallCount);
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, afterSeqChange.Command.Kind);
        Assert.Equal(10001, afterSeqChange.Command.CodeId);
        Assert.Equal(0, afterSeqChange.Command.OptionSlotIndex);
        Assert.Equal(10001, sm.PlannedCodeId);
        Assert.Equal(0, sm.PlannedSlotIndex);
        Assert.Equal(AbyssCodeTransactionState.WaitingForCardSelected, sm.State);
    }

    [Fact]
    public void WaitingForCardSelected_PopupInstanceIdChange_TriggersFreshReevaluation()
    {
        var picker = new StubCodePicker();
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 1,
            SelectedCodeId = 10002,
            Reason = "initial pick"
        });
        picker.SelectDecisions.Enqueue(new AbyssCodePickDecision
        {
            DecisionKind = AbyssCodeDecisionKind.Select,
            SelectedIndex = 2,
            SelectedCodeId = 10003,
            Reason = "repick on popup instance change"
        });
        var sm = new AbyssCodeTransactionStateMachine(picker) { ActionCooldownSeconds = 0.1f };
        long[] sameIds = { 10001, 10002, 10003 };

        AbyssCodeTransactionResult initial = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 10, remainingReroll: 1, rerollSeq: 0, candidateIds: sameIds)
        });
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, initial.Command.Kind);
        Assert.Equal(10002, initial.Command.CodeId);
        Assert.Equal(AbyssCodeTransactionState.WaitingForCardSelected, sm.State);

        AbyssCodeTransactionResult afterPopupChange = sm.Tick(new AbyssCodeTransactionInput
        {
            UnscaledDeltaTime = 0.2f,
            ActivePopup = AbyssNavPopupKind.CodeSelectPopup,
            SelectSnapshot = MakeSelectSnapshot(popupId: 11, remainingReroll: 1, rerollSeq: 0, candidateIds: sameIds)
        });
        Assert.Equal(2, picker.PickCodeCallCount);
        Assert.Equal(AbyssNavCommandKind.SelectCodeOption, afterPopupChange.Command.Kind);
        Assert.Equal(10003, afterPopupChange.Command.CodeId);
        Assert.Equal(2, afterPopupChange.Command.OptionSlotIndex);
        Assert.Equal(10003, sm.PlannedCodeId);
        Assert.Equal(2, sm.PlannedSlotIndex);
        Assert.Equal(AbyssCodeTransactionState.WaitingForCardSelected, sm.State);
    }
}
