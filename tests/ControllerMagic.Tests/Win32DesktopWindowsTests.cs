using System.Drawing;
using Xunit;

namespace ControllerMagic.Tests;

public class Win32DesktopWindowsTests
{
    // A window keeps its size as its app sees it between screens with different scaling; the app itself is
    // per-monitor aware. A maximized window is moved on a path of its own, which returns early.
    [Theory]
    [InlineData(true, "maximized")]
    [InlineData(false, "restored")]
    public void AMove_IsMadeInTheSizesOfAnAppThatIgnoresScaling(bool maximized, string path)
    {
        var seen = new List<(string Call, int Awareness)>();
        void Note(string call) => seen.Add((call, ThreadDpi.Awareness()));
        var windows = new Win32DesktopWindows(
            _ =>
            {
                Note("work area");
                return new Rectangle(0, 0, 1920, 1040);
            },
            _ =>
            {
                Note("zoomed");
                return maximized;
            },
            (_, _, _) => Note("maximized"),
            (_, _, _) => Note("restored"));
        using var app = ThreadDpi.AsTheApp();

        windows.MoveNow(window: 0, monitor: 0);

        Assert.Equal([("work area", 0), ("work area", 0), ("zoomed", 0), (path, 0)], seen);
        Assert.Equal(2, ThreadDpi.Awareness());
    }
}
