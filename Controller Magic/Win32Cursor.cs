using System.Runtime.InteropServices;

namespace ControllerMagic;

internal interface ICursor
{
    Point Position { get; }

    // Every monitor together.
    Rectangle VirtualScreen { get; }

    void Place(Point position);

    // Resets the display and sleep idle timers, as real input would.
    void KeepDisplayAwake();
}

internal sealed class Win32Cursor : ICursor
{
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    public Point Position => GetCursorPos(out var point) ? point : Point.Empty;

    // Both gates are for the poll thread, which calls these on every cursor move.
    private static readonly TimeSpan ThrottleInterval = TimeSpan.FromSeconds(1);
    private readonly IntervalGate _screenRefresh = new(TimeProvider.System, ThrottleInterval);
    private readonly IntervalGate _keepAwakeThrottle = new(TimeProvider.System, ThrottleInterval);
    private Rectangle _virtualScreen;

    // Re-read at most once a second: a display change is rare, and a move is made ~125 times a second.
    public Rectangle VirtualScreen
    {
        get
        {
            if (_screenRefresh.TryEnter())
            {
                _virtualScreen = new(
                    GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
                    GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
            }

            return _virtualScreen;
        }
    }

    public void Place(Point position) => SetCursorPos(position.X, position.Y);

    private bool _keepAwakeFailureLogged;

    // Without ES_CONTINUOUS this is a one-off reset, so nothing is left held when moves stop.
    // Once a second is far inside any idle timeout.
    public void KeepDisplayAwake()
    {
        if (!_keepAwakeThrottle.TryEnter())
            return;

        if (SetThreadExecutionState(ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED) != 0 || _keepAwakeFailureLogged)
            return;

        _keepAwakeFailureLogged = true;
        AppLog.Default.Warning("Win32Cursor: SetThreadExecutionState failed; the display may dim while the stick moves the cursor");
    }
}
