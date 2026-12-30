using System.Runtime.InteropServices;
using Xunit;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace ControllerMagic.Tests;

public class Win32CursorTests
{
    private const nint PerMonitorV2 = -4;

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    private static extern nint GetThreadDpiAwarenessContext();

    [DllImport("user32.dll")]
    private static extern int GetAwarenessFromDpiAwarenessContext(nint context);

    private static int Awareness() => GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext());

    // Cursor speed is tuned to the coordinates an unaware app gets; the app itself is per-monitor aware.
    [Fact]
    public void EveryReadAndMove_IsInTheCoordinatesOfAnAppThatIgnoresScaling()
    {
        var seen = new List<int>();
        var cursor = new Win32Cursor(
            (out Point position) =>
            {
                seen.Add(Awareness());
                position = default;
                return true;
            },
            (_, _) =>
            {
                seen.Add(Awareness());
                return true;
            },
            _ =>
            {
                seen.Add(Awareness());
                return 1;
            });
        nint previous = SetThreadDpiAwarenessContext(PerMonitorV2);
        try
        {
            _ = cursor.VirtualScreen;
            _ = cursor.Position;
            cursor.Place(default);

            Assert.Equal(Enumerable.Repeat(0, 6), seen);
            Assert.Equal(2, Awareness());
        }
        finally
        {
            _ = SetThreadDpiAwarenessContext(previous);
        }
    }
}
