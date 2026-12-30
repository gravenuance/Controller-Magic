using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace ControllerMagic.Tests;

// The test thread's DPI awareness, to see which one a call was made under.
internal static class ThreadDpi
{
    private const nint PerMonitorV2 = -4;

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    private static extern nint GetThreadDpiAwarenessContext();

    [DllImport("user32.dll")]
    private static extern int GetAwarenessFromDpiAwarenessContext(nint context);

    // 0 ignores scaling, 2 is per monitor.
    public static int Awareness() => GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext());

    // As the app runs, until disposed.
    public static Scope AsTheApp() => new(SetThreadDpiAwarenessContext(PerMonitorV2));

    internal readonly ref struct Scope(nint previous)
    {
        public void Dispose() => _ = SetThreadDpiAwarenessContext(previous);
    }
}
