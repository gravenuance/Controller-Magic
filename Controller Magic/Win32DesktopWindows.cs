using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ControllerMagic;

internal sealed class Win32DesktopWindows : IDesktopWindows
{
    private static readonly HashSet<string> TaskbarClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "TaskListThumbnailWnd",
        "XamlExplorerHostIslandWindow",
    };

    // Start, search, flyouts, the desktop and task switchers already open where the taskbar was clicked.
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "TaskListThumbnailWnd",
        "XamlExplorerHostIslandWindow",
        "Windows.UI.Core.CoreWindow",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "MultitaskingViewFrame",
        "ForegroundStaging",
        "Progman",
        "WorkerW",
    };

    private const uint GA_ROOT = 2;
    private const uint GW_OWNER = 4;
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const long WS_CHILD = 0x40000000;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int DWMWA_CLOAKED = 14;
    private const int SW_SHOWMAXIMIZED = 3;
    private const int SW_SHOWNOACTIVATE = 4;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);

        public static RECT From(Rectangle r) => new() { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public Point ptMinPosition;
        public Point ptMaxPosition;
        public RECT rcNormalPosition;
    }

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point lpPoint);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint gaFlags);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hWnd, uint uCmd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hWnd, char[] lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(nint hWnd, out int lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(Point pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(nint hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPlacement(nint hWnd, ref WINDOWPLACEMENT lpwndpl);

    // Returns whether the window was visible before, not success.
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    // Reused on the poll thread only; class names are at most 256 characters.
    private readonly char[] _className = new char[257];

    // What a move asks of Windows; a test stands in for them, so that it needs no window.
    private readonly Func<nint, Rectangle> _workArea;
    private readonly Func<nint, bool> _isZoomed;
    private readonly Action<nint, Rectangle, Rectangle> _moveMaximized;
    private readonly Action<nint, Rectangle, Rectangle> _moveRestored;

    public Win32DesktopWindows()
        : this(WorkArea, IsZoomed, MoveMaximized, MoveRestored)
    {
    }

    internal Win32DesktopWindows(
        Func<nint, Rectangle> workArea,
        Func<nint, bool> isZoomed,
        Action<nint, Rectangle, Rectangle> moveMaximized,
        Action<nint, Rectangle, Rectangle> moveRestored)
    {
        _workArea = workArea;
        _isZoomed = isZoomed;
        _moveMaximized = moveMaximized;
        _moveRestored = moveRestored;
    }

    public nint ForegroundWindow => GetForegroundWindow();

    public nint? TaskbarMonitorUnderCursor()
    {
        if (!GetCursorPos(out var cursor))
            return null;

        nint root = GetAncestor(WindowFromPoint(cursor), GA_ROOT);
        return root != 0 && TaskbarClasses.Contains(ClassName(root)) ? MonitorFromPoint(cursor, MONITOR_DEFAULTTONEAREST) : null;
    }

    public nint MonitorOf(nint window) => MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);

    public HashSet<nint> TopLevelWindows()
    {
        var windows = new HashSet<nint>();
        EnumWindows((hWnd, _) => windows.Add(hWnd) || true, 0);
        return windows;
    }

    public WindowReadiness Readiness(nint window)
    {
        if (GetWindow(window, GW_OWNER) != 0
            || (GetWindowLongPtr(window, GWL_STYLE) & WS_CHILD) != 0
            || (GetWindowLongPtr(window, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0
            || ShellClasses.Contains(ClassName(window)))
            return WindowReadiness.NotAnAppWindow;

        _ = GetWindowThreadProcessId(window, out int pid);
        if (pid == Environment.ProcessId)
            return WindowReadiness.NotAnAppWindow;

        bool cloaked = DwmGetWindowAttribute(window, DWMWA_CLOAKED, out int cloak, sizeof(int)) == 0 && cloak != 0;
        return !IsWindowVisible(window) || IsIconic(window) || cloaked ? WindowReadiness.NotYetShown : WindowReadiness.Ready;
    }

    public bool IsMinimized(nint window) => IsIconic(window);

    public void MoveToMonitor(nint window, nint monitor) => _ = Task.Run(() =>
    {
        try
        {
            MoveNow(window, monitor);
        }
        catch (Win32Exception ex)
        {
            AppLog.Default.Warning($"TaskbarClickFollower: couldn't move window 0x{window:X} to the cursor's monitor (Win32 error {ex.NativeErrorCode}); it may be elevated", ex);
        }
    });

    internal void MoveNow(nint window, nint monitor)
    {
        // A window keeps its size as its app sees it when the screens are scaled differently.
        using var unaware = Dpi.UnawareThread();
        var from = _workArea(MonitorOf(window));
        var to = _workArea(monitor);

        if (_isZoomed(window))
        {
            _moveMaximized(window, from, to);
            return;
        }

        _moveRestored(window, from, to);
    }

    // SetWindowPlacement alone only changes a maximized window's restore rect, so it's restored onto the target
    // monitor and maximized again there.
    private static void MoveMaximized(nint window, Rectangle from, Rectangle to)
    {
        var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(window, ref placement))
            throw new Win32Exception();

        // Restore rects are in workspace coordinates, offset from the screen's by the primary taskbar.
        var offset = WorkspaceOffset();
        var normal = placement.rcNormalPosition.ToRectangle();
        normal.Offset(offset);
        var moved = TaskbarClickFollower.Relocate(normal, from, to);
        moved.Offset(-offset.X, -offset.Y);
        placement.rcNormalPosition = RECT.From(moved);
        placement.showCmd = SW_SHOWNOACTIVATE;
        if (!SetWindowPlacement(window, ref placement))
            throw new Win32Exception();
        _ = ShowWindow(window, SW_SHOWMAXIMIZED);
    }

    private static void MoveRestored(nint window, Rectangle from, Rectangle to)
    {
        if (!GetWindowRect(window, out var rect))
            throw new Win32Exception();
        var target = TaskbarClickFollower.Relocate(rect.ToRectangle(), from, to);
        if (!SetWindowPos(window, 0, target.X, target.Y, target.Width, target.Height, SWP_NOZORDER | SWP_NOACTIVATE))
            throw new Win32Exception();
    }

    private static Rectangle WorkArea(nint monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            throw new Win32Exception();
        return info.rcWork.ToRectangle();
    }

    private static Point WorkspaceOffset()
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromPoint(Point.Empty, MONITOR_DEFAULTTONEAREST), ref info))
            throw new Win32Exception();
        return new Point(info.rcWork.Left - info.rcMonitor.Left, info.rcWork.Top - info.rcMonitor.Top);
    }

    private string ClassName(nint window)
    {
        int length = GetClassName(window, _className, _className.Length);
        return length > 0 ? new string(_className, 0, length) : string.Empty;
    }
}
