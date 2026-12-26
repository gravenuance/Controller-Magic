using Xunit;

namespace ControllerMagic.Tests;

public class ControllerPollerPauseTests
{
    [Fact]
    public void StandDownIfPaused_WhenPaused_StandsDownAndWaitsTheSlowInterval()
    {
        var harness = new PassthroughHarness();
        using var poller = TestPoller.Create(harness.Controller);
        harness.TickWithPad();
        poller.Paused = true;

        int? sleepMs = poller.StandDownIfPaused();

        Assert.Equal(250, sleepMs);
        Assert.False(harness.HidHide.Cloaked);
        Assert.Equal("Paused", poller.ControllerStatusText);
    }

    [Fact]
    public void StandDownIfPaused_WhenRunning_LeavesEverythingAlone()
    {
        var harness = new PassthroughHarness();
        using var poller = TestPoller.Create(harness.Controller);
        harness.TickWithPad();

        int? sleepMs = poller.StandDownIfPaused();

        Assert.Null(sleepMs);
        Assert.True(harness.HidHide.Cloaked);
        Assert.Equal("No controller detected", poller.ControllerStatusText);
    }

    [Fact]
    public void StandDownForPause_WhilePassthroughActive_UncloaksTheRealPad()
    {
        var harness = new PassthroughHarness();
        using var poller = TestPoller.Create(harness.Controller);
        harness.TickWithPad();

        poller.StandDownForPause();

        Assert.False(harness.HidHide.Cloaked);
    }

    [Fact]
    public void StandDownForPause_InKeyboardMode_LeavesItAndTellsTheOverlay()
    {
        using var poller = TestPoller.Create();
        poller.ProcessButtons(new PadState { IsConnected = true, Buttons = PadButtons.LeftThumb });
        Assert.True(poller.KeyboardMode);
        var raised = new List<bool>();
        poller.KeyboardModeChanged += raised.Add;

        poller.StandDownForPause();

        Assert.False(poller.KeyboardMode);
        Assert.Equal([false], raised);
    }

    [Fact]
    public void StandDownForPause_OutsideKeyboardMode_RaisesNoKeyboardChange()
    {
        using var poller = TestPoller.Create();
        var raised = new List<bool>();
        poller.KeyboardModeChanged += raised.Add;

        poller.StandDownForPause();

        Assert.Empty(raised);
    }

    [Fact]
    public void StandDownForPause_ReportsPausedAndNoController()
    {
        using var poller = TestPoller.Create();
        poller.IsControllerConnected = true;

        poller.StandDownForPause();

        Assert.False(poller.IsControllerConnected);
        Assert.Equal("Paused", poller.ControllerStatusText);
    }

    [Fact]
    public void TrackConnection_NamesThePadInUse_AndAgainAfterAPause()
    {
        using var poller = TestPoller.Create();
        var dualSense = new PadConnection("DualSense", Identity: null, Serial: 1);

        poller.TrackConnection(dualSense);
        Assert.Equal("Connected: DualSense", poller.ControllerStatusText);

        poller.TrackConnection(new PadConnection("Xbox", Identity: null, Serial: 2));
        Assert.Equal("Connected: Xbox", poller.ControllerStatusText);

        poller.TrackConnection(dualSense);
        poller.StandDownForPause();
        poller.TrackConnection(dualSense);
        Assert.Equal("Connected: DualSense", poller.ControllerStatusText);

        poller.TrackConnection(null);
        Assert.Equal("No controller detected", poller.ControllerStatusText);
    }

    [Fact]
    public void StandDownForPause_ClickHeldOnA_IsReleased()
    {
        var desktop = new FakeDesktopInput();
        using var poller = TestPoller.Create(input: desktop);
        poller.ProcessButtons(new PadState { IsConnected = true, Buttons = PadButtons.A });
        Assert.Equal(InputAction.LeftDown, Assert.Single(desktop.Batches)[0].Action);

        poller.StandDownForPause();

        Assert.Equal(2, desktop.Batches.Count);
        Assert.Equal(InputAction.LeftUp, desktop.Batches[1][0].Action);
    }
}
