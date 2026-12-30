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

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern nint GetWindowLongPtr(IntPtr hWnd, int nIndex);

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int GWL_STYLE = -16;
    private const long WS_CAPTION = 0x00C00000;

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

        var bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        bool maximized = IsZoomed(window);
        long style = GetWindowLongPtr(window, GWL_STYLE);
        foreach (var screen in Screen.AllScreens)
        {
            if (IsFullscreen(bounds, screen.Bounds, maximized, style))
                return ForegroundState.Fullscreen;
        }

        return ForegroundState.Windowed;
    }

    // A window only counts as fullscreen if it exactly matches one monitor's bounds on all four
    // sides. Width and height alone would also match a window that's merely the right size but
    // straddles a monitor boundary. Where no taskbar takes room, a maximized window fills the screen too; it
    // keeps its caption, which games and browsers drop to go fullscreen.
    internal static bool IsFullscreen(Rectangle window, Rectangle screen, bool maximized, long style) =>
        window == screen && !(maximized && (style & WS_CAPTION) == WS_CAPTION);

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
