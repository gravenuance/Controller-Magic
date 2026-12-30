using Xunit;

namespace ControllerMagic.Tests;

public class Win32CursorTests
{
    // Cursor speed is tuned to the coordinates an unaware app gets; the app itself is per-monitor aware.
    [Fact]
    public void EveryReadAndMove_IsInTheCoordinatesOfAnAppThatIgnoresScaling()
    {
        var seen = new List<int>();
        var cursor = new Win32Cursor(
            (out Point position) =>
            {
                seen.Add(ThreadDpi.Awareness());
                position = default;
                return true;
            },
            (_, _) =>
            {
                seen.Add(ThreadDpi.Awareness());
                return true;
            },
            _ =>
            {
                seen.Add(ThreadDpi.Awareness());
                return 1;
            });
        using var app = ThreadDpi.AsTheApp();

        _ = cursor.VirtualScreen;
        _ = cursor.Position;
        cursor.Place(default);

        Assert.Equal(Enumerable.Repeat(0, 6), seen);
        Assert.Equal(2, ThreadDpi.Awareness());
    }
}
