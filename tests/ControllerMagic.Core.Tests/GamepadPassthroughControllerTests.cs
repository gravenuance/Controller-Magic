using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class GamepadPassthroughControllerTests
{
    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, true, false)]
    public void ComputeShouldBeActive_AllCombinations_RequiresSettingOnDriversReadyAndNotSuspended(
        bool settingOn, bool driversReady, bool fullscreenSuspended, bool expected)
    {
        bool actual = GamepadPassthroughController.ComputeShouldBeActive(settingOn, driversReady, fullscreenSuspended);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Tick_SettingOnWithPad_BlocksAndCloaksIt()
    {
        var harness = new PassthroughHarness();

        harness.TickWithPad();

        Assert.Equal([PassthroughHarness.Device.InterfacePath], harness.HidHide.BlockedPaths);
        Assert.True(harness.HidHide.Cloaked);
    }

    // Regression: a failed cloak was recorded as done, so the pad stayed visible with no retry.
    [Fact]
    public void Tick_CloakFails_RetriesAfterADelay()
    {
        var harness = new PassthroughHarness { SettingOn = false };
        harness.TickWithoutPad();
        harness.SettingOn = true;
        harness.HidHide.FailCloakChanges = 1;

        harness.TickWithPad();
        bool hiddenAfterFailure = harness.HidHide.Cloaked;
        int attempts = harness.HidHide.CloakChangeAttempts;
        harness.TickWithPad();
        int attemptsBeforeDelay = harness.HidHide.CloakChangeAttempts;
        harness.Clock.Advance(GamepadPassthroughController.CloakRetryDelay);
        harness.TickWithPad();

        Assert.False(hiddenAfterFailure);
        Assert.Equal(attempts, attemptsBeforeDelay);
        Assert.True(harness.HidHide.Cloaked);
    }

    // Regression: a failed uncloak for a fullscreen game was recorded as done, so the game never got the pad.
    [Fact]
    public void Tick_UncloakForFullscreenFails_RetriesUntilThePadIsVisible()
    {
        var harness = new PassthroughHarness();
        harness.TickWithPad();
        harness.Controller.SetFullscreenSuspended(true);
        harness.HidHide.FailCloakChanges = 2;

        harness.TickWithoutPad();
        harness.Clock.Advance(GamepadPassthroughController.CloakRetryDelay);
        harness.TickWithoutPad();
        bool hiddenAfterTwoFailures = harness.HidHide.Cloaked;
        harness.Clock.Advance(GamepadPassthroughController.CloakRetryDelay);
        harness.TickWithoutPad();
        bool hiddenBeforeBackoffEnds = harness.HidHide.Cloaked;
        harness.Clock.Advance(GamepadPassthroughController.CloakRetryDelay);
        harness.TickWithoutPad();

        Assert.True(hiddenAfterTwoFailures);
        Assert.True(hiddenBeforeBackoffEnds);
        Assert.False(harness.HidHide.Cloaked);
    }

    [Fact]
    public void ReconnectNeeded_PadConnectedBeforeHiding_IsSet()
    {
        var harness = new PassthroughHarness();

        harness.TickWithPad();

        Assert.True(harness.Controller.ReconnectNeeded);
    }

    [Fact]
    public void ReconnectNeeded_PadReconnectsWhileHidden_IsCleared()
    {
        var harness = new PassthroughHarness();
        harness.TickWithPad();

        harness.TickWithoutPad();
        var reopened = PassthroughHarness.Pad with { Serial = 3 };
        harness.Controller.Tick([reopened]);

        Assert.False(harness.Controller.ReconnectNeeded);
    }

    // Regression: a second pad replaced the first one's connection, so its hint was lost.
    [Fact]
    public void ReconnectNeeded_AnotherPadArrivesHidden_IsStillSet()
    {
        var harness = new PassthroughHarness();
        harness.TickWithPad();

        harness.TickWithBoth();

        Assert.True(harness.Controller.ReconnectNeeded);
    }

    // Regression: the hint went away with the first reconnect while a spare pad was still visible.
    [Fact]
    public void ReconnectNeeded_OnlyOneOfTwoPadsReconnected_IsStillSet()
    {
        var harness = new PassthroughHarness();
        harness.TickWithBoth();

        harness.Controller.Tick([PassthroughHarness.OtherPad]);
        var reopened = PassthroughHarness.Pad with { Serial = 3 };
        harness.Controller.Tick([PassthroughHarness.OtherPad, reopened]);
        bool afterOneReconnect = harness.Controller.ReconnectNeeded;
        harness.Controller.Tick([reopened]);

        Assert.True(afterOneReconnect);
        Assert.False(harness.Controller.ReconnectNeeded);
    }

    // Regression: blocking the first Xbox pad's slot blocked both, so the second looked long hidden.
    [Fact]
    public void ReconnectNeeded_TwoNewXboxPadsBlockedTogether_IsSetForTheSecondToo()
    {
        var harness = new PassthroughHarness();
        harness.TickWithoutPad();
        harness.HidHide.XInputPadsStillUnblocked = true;
        var first = new PadConnection("Xbox", new PhysicalDeviceIdentity("XInput#0", 0x045E, 0x02FF), Serial: 1);
        var second = new PadConnection("Xbox", new PhysicalDeviceIdentity("XInput#1", 0x045E, 0x02FF), Serial: 2);
        harness.Controller.Tick([first, second]);

        harness.Controller.Tick([second]);

        Assert.True(harness.Controller.ReconnectNeeded);
    }

    // An idle pad left visible would still open Big Picture with its Guide button.
    [Fact]
    public void Tick_SecondPadNotInUse_IsBlockedTooAndOnlyOnce()
    {
        var harness = new PassthroughHarness();

        harness.TickWithBoth();
        harness.TickWithBoth();

        Assert.Equal(
            [@"\\?\hid#vid_054c&pid_0ce6#fake", @"\\?\hid#vid_057e&pid_2009#fake"],
            harness.HidHide.BlockedPaths);
    }

    [Fact]
    public void ReconnectNeeded_BlockFailed_IsNotSet()
    {
        var harness = new PassthroughHarness();
        harness.HidHide.NextBlockResult = BlockResult.Failed;

        harness.TickWithPad();

        Assert.False(harness.Controller.ReconnectNeeded);
    }

    [Fact]
    public void ReconnectNeeded_NoPadEverConnected_IsNotSet()
    {
        var harness = new PassthroughHarness();

        harness.TickWithoutPad();

        Assert.False(harness.Controller.ReconnectNeeded);
    }

    [Fact]
    public void Shutdown_WithATransitionStillPending_ItCannotCloakTheRealPadAfterwards()
    {
        var harness = new PassthroughHarness { SettingOn = false };
        harness.TickWithoutPad();
        harness.SettingOn = true;
        harness.Runner.Hold = true;
        harness.TickWithoutPad();

        harness.Controller.Shutdown();
        harness.Runner.RunHeld();

        Assert.False(harness.HidHide.Cloaked);
    }

    // Regression: every launch and exit turned off HidHide cloaking another tool had turned on.
    [Fact]
    public void FirstTickAndShutdown_SettingOff_LeaveAnotherToolsCloakingOn()
    {
        var harness = new PassthroughHarness { SettingOn = false };
        harness.HidHide.Cloaked = true;

        harness.TickWithoutPad();
        bool afterStart = harness.HidHide.Cloaked;
        harness.Controller.Shutdown();

        Assert.True(afterStart);
        Assert.True(harness.HidHide.Cloaked);
    }

    [Fact]
    public void FirstTick_SettingOn_ClearsCloakingAPreviousRunLeftOn()
    {
        var harness = new PassthroughHarness();
        harness.HidHide.Cloaked = true;
        harness.Runner.Hold = true;

        harness.TickWithoutPad();
        harness.Runner.RunHeld();

        Assert.False(harness.HidHide.Cloaked);
    }

    // Regression: the startup uncloak ran alongside the first cloak and could land after it.
    [Fact]
    public void FirstTick_StartupUncloakStillRunning_NoCloakStartsUntilItFinishes()
    {
        var harness = new PassthroughHarness();
        harness.Controller.RefreshDriverStatus();
        harness.Runner.Hold = true;
        harness.Runner.HeldWorkPending = true;

        harness.TickWithoutPad();
        harness.TickWithoutPad();
        int heldBeforeReset = harness.Runner.HeldCount;
        harness.Runner.RunHeld();
        harness.TickWithoutPad();
        harness.Runner.RunHeld();

        Assert.Equal(1, heldBeforeReset);
        Assert.True(harness.HidHide.Cloaked);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void AllowListBeforeDeviceScan_OnlyWithTheSettingOn_ListsTheApp(bool settingOn, int expectedCalls)
    {
        var harness = new PassthroughHarness { SettingOn = settingOn };

        harness.Controller.AllowListBeforeDeviceScan();

        Assert.Equal(expectedCalls, harness.HidHide.AllowListCalls);
    }

    [Fact]
    public void Tick_AfterShutdown_ChangesNothing()
    {
        var harness = new PassthroughHarness();
        harness.TickWithoutPad();
        harness.Controller.Shutdown();

        harness.TickWithPad();

        Assert.False(harness.HidHide.Cloaked);
    }

    [Fact]
    public void Shutdown_WhileHiding_UnhidesThePad()
    {
        var harness = new PassthroughHarness();
        harness.TickWithPad();
        Assert.True(harness.HidHide.Cloaked);

        harness.Controller.Shutdown();

        Assert.False(harness.HidHide.Cloaked);
    }

    [Fact]
    public void Tick_SettingOnAndHidHideInstalled_HidesWithoutAnyOtherDriver()
    {
        var harness = new PassthroughHarness();

        harness.TickWithoutPad();

        Assert.True(harness.HidHide.Cloaked);
    }

    [Fact]
    public void Tick_HidHideNotInstalled_NeverHides()
    {
        var harness = new PassthroughHarness { HidHideInstalled = false };

        harness.TickWithPad();
        harness.TickWithPad();

        Assert.False(harness.HidHide.Cloaked);
    }

    [Fact]
    public void Tick_SettingTurnedOff_UnhidesThePad()
    {
        var harness = new PassthroughHarness();
        harness.TickWithPad();

        harness.SettingOn = false;
        harness.TickWithPad();

        Assert.False(harness.HidHide.Cloaked);
    }

    [Fact]
    public void Tick_FullscreenSuspendedThenResumed_UnhidesThenHidesAgain()
    {
        var harness = new PassthroughHarness();
        harness.TickWithPad();

        harness.Controller.SetFullscreenSuspended(true);
        harness.TickWithPad();
        bool hiddenWhileSuspended = harness.HidHide.Cloaked;
        harness.Controller.SetFullscreenSuspended(false);
        harness.TickWithPad();

        Assert.False(hiddenWhileSuspended);
        Assert.True(harness.HidHide.Cloaked);
    }
}

public class PassthroughTargetTests
{
    [Fact]
    public void ComputeTarget_SettingOnWithNoControllerConnected_KeepsHidingOnSoAnArrivingPadIsHiddenFromTheStart()
    {
        var target = GamepadPassthroughController.ComputeTarget(
            settingOn: true, driversReady: true, fullscreenSuspended: false, unblockedConnections: false);

        Assert.Equal(new PassthroughTarget(Hiding: true, BlockConnections: false), target);
    }

    [Fact]
    public void ComputeTarget_NewUnblockedConnection_BlocksIt()
    {
        var target = GamepadPassthroughController.ComputeTarget(
            settingOn: true, driversReady: true, fullscreenSuspended: false, unblockedConnections: true);

        Assert.Equal(new PassthroughTarget(Hiding: true, BlockConnections: true), target);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void ComputeTarget_HidingNotWanted_EverythingOff(bool settingOn, bool driversReady, bool fullscreenSuspended)
    {
        var target = GamepadPassthroughController.ComputeTarget(
            settingOn, driversReady, fullscreenSuspended, unblockedConnections: true);

        Assert.Equal(default, target);
    }

    [Fact]
    public void CloakLost_WhileHiding_HidesAgainAfterADelay()
    {
        var harness = new PassthroughHarness();
        harness.TickWithPad();
        harness.HidHide.Cloaked = false;

        harness.Controller.CloakLost();
        harness.TickWithPad();
        bool hiddenAtOnce = harness.HidHide.Cloaked;
        harness.Clock.Advance(GamepadPassthroughController.CloakRetryDelay);
        harness.TickWithPad();

        Assert.False(hiddenAtOnce);
        Assert.True(harness.HidHide.Cloaked);
    }

    // What is left of a hiding that failed must not stay in place when nobody wants it any more.
    [Fact]
    public void CloakLost_WithTheSettingTurnedOff_IsStillUndone()
    {
        var harness = new PassthroughHarness();
        harness.TickWithPad();

        harness.Controller.CloakLost();
        harness.SettingOn = false;
        harness.TickWithPad();

        Assert.False(harness.HidHide.Cloaked);
    }

    [Fact]
    public void CloakLost_WhenUndoingFails_IsUndoneLater()
    {
        var harness = new PassthroughHarness();
        harness.TickWithPad();
        harness.HidHide.FailCloakChanges = 1;

        harness.Controller.CloakLost();
        harness.SettingOn = false;
        harness.TickWithPad();
        bool hiddenAfterFailure = harness.HidHide.Cloaked;
        harness.Clock.Advance(GamepadPassthroughController.CloakRetryDelay);
        harness.TickWithPad();

        Assert.True(hiddenAfterFailure);
        Assert.False(harness.HidHide.Cloaked);
    }

    // Each try reconnects the pad, so a hiding that never lasts must not be tried every second.
    [Fact]
    public void CloakLost_AgainAndAgain_WaitsLongerEachTime()
    {
        var harness = new PassthroughHarness();
        harness.TickWithPad();
        harness.Controller.CloakLost();
        harness.TickWithPad();
        harness.Clock.Advance(GamepadPassthroughController.CloakRetryDelay);
        harness.TickWithPad();
        bool hiddenAfterFirstLoss = harness.HidHide.Cloaked;

        harness.Controller.CloakLost();
        harness.TickWithPad();
        harness.Clock.Advance(GamepadPassthroughController.CloakRetryDelay);
        harness.TickWithPad();
        bool hiddenTooSoon = harness.HidHide.Cloaked;
        harness.Clock.Advance(GamepadPassthroughController.CloakRetryDelay);
        harness.TickWithPad();

        Assert.True(hiddenAfterFirstLoss);
        Assert.False(hiddenTooSoon);
        Assert.True(harness.HidHide.Cloaked);
    }

    [Fact]
    public void Tick_HidingThatNeedsNoBlocking_NeverAsksToReconnect()
    {
        var harness = new PassthroughHarness();
        harness.HidHide.NextBlockResult = BlockResult.NotNeeded;

        harness.TickWithPad();
        harness.TickWithPad();

        Assert.True(harness.HidHide.Cloaked);
        Assert.False(harness.Controller.ReconnectNeeded);
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    public void ShouldAskToReconnect_OnlyAConnectionThatArrivedCloakedAndAlreadyBlockedIsClean(
        bool cloakedAtArrival, bool wasAlreadyBlocked, bool expected)
    {
        Assert.Equal(expected, GamepadPassthroughController.ShouldAskToReconnect(cloakedAtArrival, wasAlreadyBlocked));
    }
}
