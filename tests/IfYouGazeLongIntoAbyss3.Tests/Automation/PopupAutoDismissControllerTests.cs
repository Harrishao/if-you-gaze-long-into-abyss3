using System;
using IfYouGazeLongIntoAbyss3.Automation.Core;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Automation;

public class PopupAutoDismissControllerTests
{
    [Fact]
    public void LoginBonusScene_SkipsThenClosesSimpleRewardAndLoginBonus()
    {
        var controller = new PopupAutoDismissController();

        var simpleRewardWithSkip = new GameScreenState(
            Scene: GameSceneKind.LoginBonus,
            RawSceneName: "LoginBonus",
            TopPopup: TopPopupKind.SimpleReward,
            TopPopupSkipClickable: true);

        Assert.True(PopupAutoDismissController.IsManagedStartupPopup(simpleRewardWithSkip));
        var a1 = controller.Tick(simpleRewardWithSkip, 0.7f, cooldownSeconds: 0.5f);
        Assert.Equal(AutomationActionKind.ClickTopPopupLoginSkip, a1.Kind);

        var a2 = controller.Tick(simpleRewardWithSkip, 0.6f, cooldownSeconds: 0.5f);
        Assert.Equal(AutomationActionKind.ClickTopPopupLoginSkip, a2.Kind);

        // Fallback to Close after 2 skip attempts even if Skip remains clickable
        var a3 = controller.Tick(simpleRewardWithSkip, 0.6f, cooldownSeconds: 0.5f);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, a3.Kind);

        var loginBonusNoSkip = new GameScreenState(
            Scene: GameSceneKind.LoginBonus,
            RawSceneName: "LoginBonus",
            TopPopup: TopPopupKind.LoginBonus,
            TopPopupSkipClickable: false);
        var a4 = controller.Tick(loginBonusNoSkip, 0.6f, cooldownSeconds: 0.5f);
        Assert.Equal(AutomationActionKind.ClickTopPopupClose, a4.Kind);
        Assert.Equal(4, controller.DismissedCount);
    }

    [Fact]
    public void HomeScene_HandlesImageBannerCloseAndPagerFallback()
    {
        var controller = new PopupAutoDismissController();

        var bannerNeedsPage = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            TopPopup: TopPopupKind.ImageBanner,
            TopPopupCloseButtonClickable: false,
            TopPopupPagerRightClickable: true);

        Assert.Equal(
            AutomationActionKind.ClickTopPopupPagerRight,
            controller.Tick(bannerNeedsPage, 0.7f, cooldownSeconds: 0.5f).Kind);

        var bannerReadyToClose = bannerNeedsPage with
        {
            TopPopupCloseButtonClickable = true,
            TopPopupPagerRightClickable = true
        };

        Assert.Equal(
            AutomationActionKind.ClickTopPopupClose,
            controller.Tick(bannerReadyToClose, 0.6f, cooldownSeconds: 0.5f).Kind);
    }

    [Fact]
    public void HomeScene_CancelsBrowserNewsConfirmAndExpiresSoon_AndClosesSafeStartupPopups()
    {
        var controller = new PopupAutoDismissController();

        var browserNews = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            TopPopup: TopPopupKind.BrowserNewsConfirm,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true);
        Assert.Equal(
            AutomationActionKind.ClickTopPopupCancel,
            controller.Tick(browserNews, 0.7f, cooldownSeconds: 0.5f).Kind);

        var expiresSoon = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            TopPopup: TopPopupKind.ExpiresSoonLimitedItem,
            TopPopupHasConfirmButton: true,
            TopPopupHasCancelButton: true);
        Assert.Equal(
            AutomationActionKind.ClickTopPopupCancel,
            controller.Tick(expiresSoon, 0.6f, cooldownSeconds: 0.5f).Kind);

        TopPopupKind[] closeKinds =
        {
            TopPopupKind.FriendPointGet,
            TopPopupKind.LoginLimitedDaysBonus,
            TopPopupKind.SubscriptionUpdate,
            TopPopupKind.ConvertItem
        };

        foreach (var kind in closeKinds)
        {
            var state = new GameScreenState(
                Scene: GameSceneKind.Home,
                RawSceneName: "Home",
                TopPopup: kind);
            Assert.Equal(
                AutomationActionKind.ClickTopPopupClose,
                controller.Tick(state, 0.6f, cooldownSeconds: 0.5f).Kind);
        }

        Assert.Equal(6, controller.DismissedCount);
    }

    [Theory]
    [InlineData(GameSceneKind.Home, TopPopupKind.None)]
    [InlineData(GameSceneKind.Home, TopPopupKind.Unknown)]
    [InlineData(GameSceneKind.Home, TopPopupKind.PresentBox)]
    [InlineData(GameSceneKind.Home, TopPopupKind.ItemReceived)]
    [InlineData(GameSceneKind.Home, TopPopupKind.PaymentConfirm)]
    [InlineData(GameSceneKind.Home, TopPopupKind.SimpleReward)]
    [InlineData(GameSceneKind.Home, TopPopupKind.ConfirmNoteButton2)]
    [InlineData(GameSceneKind.Home, TopPopupKind.PlayerLvUp)]
    [InlineData(GameSceneKind.QuestSelect, TopPopupKind.ImageBanner)]
    [InlineData(GameSceneKind.PaymentShop, TopPopupKind.BrowserNewsConfirm)]
    [InlineData(GameSceneKind.HomeMission, TopPopupKind.FriendPointGet)]
    public void SafetyWhitelist_IgnoresNonStartupOrDangerousPopups(GameSceneKind scene, TopPopupKind popup)
    {
        var controller = new PopupAutoDismissController();
        var state = new GameScreenState(
            Scene: scene,
            RawSceneName: scene.ToString(),
            TopPopup: popup,
            TopPopupTypeName: "SomePopup");

        Assert.False(PopupAutoDismissController.IsManagedStartupPopup(state));
        var action = controller.Tick(state, 1.0f, cooldownSeconds: 0.5f);
        Assert.Equal(AutomationActionKind.None, action.Kind);
        Assert.Equal(0, controller.DismissedCount);
        Assert.Equal("待机", controller.StatusMessage);
    }

    [Fact]
    public void Tick_RespectsInputBlockedClosingCooldownAndBackoffRecovery()
    {
        var controller = new PopupAutoDismissController();
        var friendPt = new GameScreenState(
            Scene: GameSceneKind.Home,
            RawSceneName: "Home",
            TopPopup: TopPopupKind.FriendPointGet);

        // Input blocked -> wait
        Assert.Equal(
            AutomationActionKind.None,
            controller.Tick(friendPt with { IsInputBlocked = true }, 1.0f, cooldownSeconds: 0.5f).Kind);

        // Closing animation -> wait
        Assert.Equal(
            AutomationActionKind.None,
            controller.Tick(friendPt with { TopPopupIsClosing = true }, 1.0f, cooldownSeconds: 0.5f).Kind);

        // Emit action #1 -> starts cooldown 0.5s
        Assert.Equal(
            AutomationActionKind.ClickTopPopupClose,
            controller.Tick(friendPt, 0.1f, cooldownSeconds: 0.5f, maxConsecutiveSameAction: 2).Kind);

        // Within cooldown -> wait
        Assert.Equal(
            AutomationActionKind.None,
            controller.Tick(friendPt, 0.2f, cooldownSeconds: 0.5f, maxConsecutiveSameAction: 2).Kind);

        // After cooldown -> emit action #2 (streak = 2 == max)
        Assert.Equal(
            AutomationActionKind.ClickTopPopupClose,
            controller.Tick(friendPt, 0.4f, cooldownSeconds: 0.5f, maxConsecutiveSameAction: 2).Kind);

        // Exceeded max consecutive actions -> enters backoff
        var backoff = controller.Tick(friendPt, 0.6f, cooldownSeconds: 0.5f, maxConsecutiveSameAction: 2);
        Assert.Equal(AutomationActionKind.None, backoff.Kind);
        Assert.True(controller.IsBackingOff);
        Assert.Contains("退避", controller.StatusMessage);

        // Popup disappears -> resets backoff and streak
        var cleanHome = new GameScreenState(Scene: GameSceneKind.Home, RawSceneName: "Home", TopPopup: TopPopupKind.None);
        Assert.Equal(AutomationActionKind.None, controller.Tick(cleanHome, 0.6f, cooldownSeconds: 0.5f, maxConsecutiveSameAction: 2).Kind);
        Assert.False(controller.IsBackingOff);
        Assert.Equal("待机", controller.StatusMessage);

        // New popup appears -> works again, then Reset clears everything
        Assert.Equal(
            AutomationActionKind.ClickTopPopupClose,
            controller.Tick(friendPt, 0.6f, cooldownSeconds: 0.5f, maxConsecutiveSameAction: 2).Kind);
        Assert.Equal(3, controller.DismissedCount);

        controller.Reset();
        Assert.Equal(0, controller.DismissedCount);
        Assert.False(controller.IsBackingOff);
        Assert.Equal("待机", controller.StatusMessage);
    }
}
