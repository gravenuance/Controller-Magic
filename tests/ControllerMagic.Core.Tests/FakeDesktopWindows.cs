namespace ControllerMagic.Tests;

internal sealed class FakeDesktopWindows : IDesktopWindows
{
    private readonly Dictionary<nint, nint> _screens = [];
    private readonly Dictionary<nint, WindowReadiness> _readiness = [];

    public nint ForegroundWindow { get; set; }
    public nint? TaskbarUnderCursor { get; set; }
    public bool WindowsCanBeListed { get; set; } = true;
    public nint? ComesToTheFrontWhileListed { get; set; }
    public HashSet<nint> Minimized { get; } = [];
    public List<(nint Window, nint Screen)> Moves { get; } = [];

    public void AddWindow(nint window, nint screen, WindowReadiness readiness = WindowReadiness.Ready)
    {
        _screens[window] = screen;
        _readiness[window] = readiness;
    }

    public void SetReadiness(nint window, WindowReadiness readiness) => _readiness[window] = readiness;

    public nint? TaskbarMonitorUnderCursor() => TaskbarUnderCursor;

    public nint MonitorOf(nint window) => _screens[window];

    public HashSet<nint>? TopLevelWindows()
    {
        ForegroundWindow = ComesToTheFrontWhileListed ?? ForegroundWindow;
        return WindowsCanBeListed ? [.. _screens.Keys] : null;
    }

    public WindowReadiness Readiness(nint window) => _readiness[window];

    public bool IsMinimized(nint window) => Minimized.Contains(window);

    public void MoveToMonitor(nint window, nint monitor)
    {
        _screens[window] = monitor;
        Moves.Add((window, monitor));
    }
}
