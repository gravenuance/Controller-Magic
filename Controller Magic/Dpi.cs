using System.Runtime.InteropServices;

namespace ControllerMagic;

// The app is per-monitor DPI aware: it lays out in 96 DPI pixels and scales them for the screen it is on.
internal static class Dpi
{
    public const int Default = 96;

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;
    private const nint DPI_AWARENESS_CONTEXT_UNAWARE = -1;

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(Point point, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    public static int Scale(int pixels, int dpi) => (int)Math.Round(pixels * dpi / (double)Default);

    public static float Factor(int dpi) => dpi / (float)Default;

    // A frame just inside the edges, as thick as 1 px is at that DPI.
    public static void DrawBorder(Graphics graphics, Size size, Color color, int dpi)
    {
        using var brush = new SolidBrush(color);
        int line = Scale(1, dpi);
        graphics.FillRectangle(brush, 0, 0, size.Width, line);
        graphics.FillRectangle(brush, 0, size.Height - line, size.Width, line);
        graphics.FillRectangle(brush, 0, 0, line, size.Height);
        graphics.FillRectangle(brush, size.Width - line, 0, line, size.Height);
    }

    public static int OfMonitorAt(Point point) =>
        GetDpiForMonitor(MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST), MDT_EFFECTIVE_DPI, out uint dpi, out _) == 0
            ? (int)dpi
            : Default;

    // Until disposed, Windows gives and takes this thread's positions and sizes as for an app that ignores scaling.
    // Cursor speed and window moves between screens are tuned to those.
    public static UnawareScope UnawareThread() => new(SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_UNAWARE));

    internal readonly ref struct UnawareScope(nint previous)
    {
        public void Dispose()
        {
            if (previous != 0)
                _ = SetThreadDpiAwarenessContext(previous);
        }
    }
}
