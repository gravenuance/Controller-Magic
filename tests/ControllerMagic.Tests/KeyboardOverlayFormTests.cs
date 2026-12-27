using System.Drawing;
using System.Runtime.InteropServices;
using Xunit;

namespace ControllerMagic.Tests;

public class KeyboardOverlayFormTests
{
    private const int WM_GETDPISCALEDSIZE = 0x02E4;

    // The tiles and the legend are drawn at fixed pixels, so a window that shrank would cut them off.
    [Fact]
    public void MovingToAScreenWithAnotherScaling_KeepsTheWindowsSize()
    {
        using var poller = WindowsPoller.Create();
        using var wheel = new KeyboardOverlayForm(poller, TimeProvider.System);

        var size = new Size(400, 400);
        nint handled = SendMessage(wheel.Handle, WM_GETDPISCALEDSIZE, wheel.DeviceDpi * 2 / 3, ref size);

        Assert.Equal(1, handled);
        Assert.Equal(new Size(600, 600), size);
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint window, int message, nint wParam, ref Size size);
}
