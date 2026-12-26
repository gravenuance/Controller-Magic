using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class ControllerPollerFullscreenTests
{
    [Fact]
    public void StandDownForFullscreen_WhilePassthroughActive_UncloaksTheRealPad()
    {
        var harness = new PassthroughHarness();
        using var poller = TestPoller.Create(harness.Controller);
        harness.TickWithPad();

        poller.StandDownForFullscreen();

        Assert.False(harness.HidHide.Cloaked);
    }
}
