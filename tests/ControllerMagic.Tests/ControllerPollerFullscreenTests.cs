using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class ControllerPollerFullscreenTests
{
    [Fact]
    public void StandDownForFullscreen_WhilePassthroughActive_UncloaksTheRealPad()
    {
        var harness = new PassthroughHarness();
        using var poller = new ControllerPoller(harness.Controller, new InputEmulator(new FakeDesktopInput()));
        harness.TickWithPad();

        poller.StandDownForFullscreen();

        Assert.False(harness.HidHide.Cloaked);
    }
}
