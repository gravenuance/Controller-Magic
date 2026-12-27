namespace ControllerMagic;

internal enum WindowReadiness
{
    // Shell surfaces, tool windows, owned dialogs and our own windows are never moved.
    NotAnAppWindow,

    // An app window still minimized, hidden or cloaked; it's looked at again next tick.
    NotYetShown,
    Ready,
}

internal interface IDesktopWindows
{
    nint ForegroundWindow { get; }

    // The monitor the cursor is on, or null when it isn't over a taskbar or its thumbnail previews.
    nint? TaskbarMonitorUnderCursor();

    nint MonitorOf(nint window);

    // Null when they can't be listed.
    HashSet<nint>? TopLevelWindows();

    WindowReadiness Readiness(nint window);

    bool IsMinimized(nint window);

    // Returns at once and logs a refusal; a move waits on the window's own thread, which a launching app keeps busy.
    void MoveToMonitor(nint window, nint monitor);
}

// The desktop lets each app pick its own monitor, so a taskbar click on one screen can open or bring up
// a window on another; this moves the windows a controller taskbar click brings up to the cursor's.
internal sealed class TaskbarClickFollower(TimeProvider clock, IDesktopWindows desktop)
{
    // Long enough for a cold launch with a splash screen.
    internal static readonly TimeSpan LaunchWindow = TimeSpan.FromSeconds(10);

    // Clicking an open app's button brings it up at once; later switches are the user's own.
    internal static readonly TimeSpan ActivationWindow = TimeSpan.FromSeconds(1.5);

    private sealed class Armed
    {
        public required long Since { get; init; }
        public required nint Monitor { get; init; }
        public required HashSet<nint> ExistingWindows { get; init; }
        public required nint PriorAppWindow { get; init; }
        public required nint LastForeground { get; set; }
    }

    private Armed? _armed;
    private nint _foregroundAtLastTick;
    private nint _lastSeenForeground;
    private nint _lastAppForeground;

    public bool IsArmed => _armed != null;

    // A completed controller left click: on the taskbar it starts watching, anywhere else it stops.
    public void OnControllerClick()
    {
        if (desktop.TaskbarMonitorUnderCursor() is not { } monitor || desktop.TopLevelWindows() is not { } windows)
        {
            _armed = null;
            return;
        }

        _armed = new Armed
        {
            Since = clock.GetTimestamp(),
            Monitor = monitor,
            ExistingWindows = windows,
            PriorAppWindow = _lastAppForeground,
            // From before the click: by now, what it brought up can be in front already.
            LastForeground = _foregroundAtLastTick,
        };
    }

    public void Tick()
    {
        nint foreground = desktop.ForegroundWindow;
        _foregroundAtLastTick = foreground;
        if (_armed == null)
        {
            TrackAppForeground(foreground);
            return;
        }

        var elapsed = clock.GetElapsedTime(_armed.Since);
        if (elapsed > LaunchWindow)
        {
            _armed = null;
            return;
        }

        if (foreground == 0 || foreground == _armed.LastForeground)
            return;

        var readiness = desktop.Readiness(foreground);
        switch (readiness)
        {
            case WindowReadiness.NotAnAppWindow:
                _armed.LastForeground = foreground;
                return;
            case WindowReadiness.NotYetShown:
                return;
            case WindowReadiness.Ready:
                break;
            default:
                throw new InvalidOperationException($"Unhandled window readiness {readiness}");
        }

        _armed.LastForeground = foreground;
        _lastAppForeground = foreground;

        if (_armed.ExistingWindows.Contains(foreground))
        {
            // Only the first window brought up by the click counts, and none if the click minimized the active app.
            var armed = _armed;
            _armed = null;
            if (elapsed > ActivationWindow || (armed.PriorAppWindow != 0 && desktop.IsMinimized(armed.PriorAppWindow)))
                return;
            Move(foreground, armed.Monitor);
            return;
        }

        // A launch stays armed: a splash screen comes up before the main window.
        Move(foreground, _armed.Monitor);
    }

    // Remembers the active app, so a click on its own button (which minimizes it) can be told apart.
    private void TrackAppForeground(nint foreground)
    {
        if (foreground == _lastSeenForeground)
            return;
        _lastSeenForeground = foreground;
        if (foreground != 0 && desktop.Readiness(foreground) == WindowReadiness.Ready)
            _lastAppForeground = foreground;
    }

    private void Move(nint window, nint monitor)
    {
        if (desktop.MonitorOf(window) != monitor)
            desktop.MoveToMonitor(window, monitor);
    }

    // Keeps the window's centre at the same relative spot in the target work area, shrunk to fit inside it.
    internal static Rectangle Relocate(Rectangle window, Rectangle fromWork, Rectangle toWork)
    {
        int width = Math.Min(window.Width, toWork.Width);
        int height = Math.Min(window.Height, toWork.Height);

        double centreX = fromWork.Width > 0 ? (window.X + window.Width / 2.0 - fromWork.X) / fromWork.Width : 0.5;
        double centreY = fromWork.Height > 0 ? (window.Y + window.Height / 2.0 - fromWork.Y) / fromWork.Height : 0.5;

        int x = (int)Math.Round(toWork.X + centreX * toWork.Width - width / 2.0);
        int y = (int)Math.Round(toWork.Y + centreY * toWork.Height - height / 2.0);

        x = Math.Clamp(x, toWork.Left, toWork.Right - width);
        y = Math.Clamp(y, toWork.Top, toWork.Bottom - height);
        return new Rectangle(x, y, width, height);
    }
}
