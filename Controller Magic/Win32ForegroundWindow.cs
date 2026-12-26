using System.Runtime.InteropServices;

namespace ControllerMagic;

// Poll thread only.
internal sealed class Win32ForegroundWindow : IForegroundWindow
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);

    // A char[] marshals by pinning directly; StringBuilder here would make the interop
    // marshaler allocate its own native buffer and copy through it twice (once into that
    // buffer, once into the StringBuilder) for no benefit, since the result is only ever
    // read once immediately below.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, char[] lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, char[] lpClassName, int nMaxCount);

    // Windows 10+ pads a normal (bordered/maximized) window's GetWindowRect with an
    // invisible ~8px resize border on each side that isn't visually real - a maximized
    // video player can be genuinely edge-to-edge on screen while GetWindowRect reports it
    // as a few pixels short/over. DWMWA_EXTENDED_FRAME_BOUNDS returns the actual visual
    // bounds instead, which lines up exactly with the monitor for both true borderless
    // fullscreen (a WS_POPUP window with no frame, where this already equals GetWindowRect)
    // and a maximized bordered window (where it doesn't).
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private static readonly IntPtr DesktopHandle = GetDesktopWindow();
    private static readonly IntPtr ShellHandle = GetShellWindow();

    private readonly ProcessNameCache _processNames = new();
    private char[] _titleBuffer = new char[256];

    public ForegroundState Read(out nint window)
    {
        window = GetForegroundWindow();
        if (window == IntPtr.Zero || window == DesktopHandle || window == ShellHandle)
            return ForegroundState.None;

        bool gotExtendedBounds = DwmGetWindowAttribute(
            window, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT rect, Marshal.SizeOf<RECT>()) == 0;

        if (!gotExtendedBounds && !GetWindowRect(window, out rect))
            return ForegroundState.None;

        return MatchesAScreen(rect) ? ForegroundState.Fullscreen : ForegroundState.Windowed;
    }

    // A window only counts as fullscreen if it exactly matches one monitor's bounds on all four
    // sides. Width and height alone would also match a window that's merely the right size but
    // straddles a monitor boundary.
    private static bool MatchesAScreen(RECT rect)
    {
        foreach (var screen in Screen.AllScreens)
        {
            var bounds = screen.Bounds;
            if (rect.Left == bounds.Left && rect.Top == bounds.Top && rect.Right == bounds.Right && rect.Bottom == bounds.Bottom)
                return true;
        }

        return false;
    }

    public string? ProcessName(nint window)
    {
        _ = GetWindowThreadProcessId(window, out int pid);
        return _processNames.NameFor(window, pid);
    }

    public ReadOnlySpan<char> Title(nint window)
    {
        int length = GetWindowTextLength(window);
        if (length == 0)
            return default;

        if (_titleBuffer.Length < length + 1)
            _titleBuffer = new char[length + 1];

        int copied = GetWindowText(window, _titleBuffer, _titleBuffer.Length);
        return copied > 0 ? _titleBuffer.AsSpan(0, copied) : default;
    }

    public string ClassName(nint window)
    {
        var buffer = new char[256];
        int copied = GetClassName(window, buffer, buffer.Length);
        return copied > 0 ? new string(buffer, 0, copied) : "unknown";
    }
}
