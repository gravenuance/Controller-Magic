using Xunit;

namespace ControllerMagic.Tests;

public class WindowsPollerTests
{
    [Fact]
    public void LeftStickClick_OpensTheKeyboardWheel()
    {
        using var poller = WindowsPoller.Create();

        poller.ProcessButtons(new PadState { IsConnected = true, Buttons = PadButtons.LeftThumb });

        Assert.True(poller.KeyboardMode);
    }
}
