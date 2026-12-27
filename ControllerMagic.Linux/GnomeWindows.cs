namespace ControllerMagic;

internal static class ShellExtensionFocus
{
    // Another window can have come to the front since the caller asked.
    public static FocusedWindow? FocusOn(this IShellExtension shell, nint window) =>
        shell.Focus is { } focus && focus.Id == window ? focus : null;
}

// The window in front, as the extension last told it. Poll thread only.
internal sealed class GnomeForegroundWindow(IShellExtension shell, ProcessNameCache processNames) : IForegroundWindow
{
    public ForegroundState Read(out nint window)
    {
        var focus = shell.Focus;
        window = focus?.Id ?? 0;
        return focus switch
        {
            null => ForegroundState.None,
            { IsFullscreen: true } => ForegroundState.Fullscreen,
            // Also without any window: GNOME gives the empty desktop no focus.
            _ => ForegroundState.Windowed,
        };
    }

    public string? ProcessName(nint window) =>
        shell.FocusOn(window) is { ProcessId: > 0 and var id } ? processNames.NameFor(window, id) : null;

    public ReadOnlySpan<char> Title(nint window) => shell.FocusOn(window)?.Title;

    public string ClassName(nint window) => shell.FocusOn(window)?.WindowClass is { Length: > 0 } name ? name : "unknown";
}

// The taskbar is GNOME's top bar and dock. Poll thread only.
internal sealed class GnomeDesktopWindows(IShellExtension shell) : IDesktopWindows
{
    private const nint UnknownMonitor = -1;

    public nint ForegroundWindow => shell.Focus?.Id ?? 0;

    public nint? TaskbarMonitorUnderCursor() => shell.Cursor() is { IsOnTaskbar: true, Monitor: var monitor } ? monitor : null;

    // The desktop leaves a window alone that is already there.
    public nint MonitorOf(nint window) => shell.FocusOn(window)?.Monitor ?? UnknownMonitor;

    public HashSet<nint>? TopLevelWindows() => shell.Windows() is { } windows ? [.. windows.Keys] : null;

    // A window that has the focus is on the screen.
    public WindowReadiness Readiness(nint window)
    {
        if (shell.FocusOn(window) is not { } focus)
            return WindowReadiness.NotYetShown;

        return focus.IsApp && focus.ProcessId != Environment.ProcessId ? WindowReadiness.Ready : WindowReadiness.NotAnAppWindow;
    }

    public bool IsMinimized(nint window) => shell.Windows()?.GetValueOrDefault(window) ?? false;

    public void MoveToMonitor(nint window, nint monitor) => shell.MoveToMonitor(window, (int)monitor);
}
