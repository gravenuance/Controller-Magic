namespace ControllerMagic;

internal enum ForegroundState
{
    // The desktop itself, or a window that can't be read.
    None,
    Windowed,
    // Fills one monitor exactly.
    Fullscreen,
}

// The window in front, as the system sees it.
internal interface IForegroundWindow
{
    ForegroundState Read(out nint window);

    // Null when the process can't be read.
    string? ProcessName(nint window);

    // Valid until the next call, so a check every 100 ms needn't allocate a string.
    ReadOnlySpan<char> Title(nint window);

    string ClassName(nint window);
}

// Whether a fullscreen game has the controller, and whether what's fullscreen is instead something
// the pad should keep driving. Poll thread only.
internal sealed class FullscreenWatcher(TimeProvider clock, IForegroundWindow foreground)
{
    // None of this changes meaningfully within 100 ms, but the poll loop asks every ~8 ms, and
    // reading the monitors, process and title that often is pure waste.
    private static readonly TimeSpan RecheckInterval = TimeSpan.FromMilliseconds(100);

    private readonly IntervalGate _recheck = new(clock, RecheckInterval);
    private bool _blocked;
    private nint _blockingWindow;

    // A watched app is fullscreen, so the pad gets arrow keys.
    public bool Watching { get; private set; }

    // A streaming service is fullscreen, so the pad gets its shortcuts too.
    public bool Streaming { get; private set; }

    public bool IsBlocked()
    {
        if (!_recheck.TryEnter())
            return _blocked;

        _blocked = Check(out nint window, out string? process);
        LogBlockingWindowChange(_blocked ? window : 0, process);
        return _blocked;
    }

    private bool Check(out nint window, out string? process)
    {
        process = null;
        switch (foreground.Read(out window))
        {
            // Often passes in a moment, as when switching windows, so what was known is kept.
            case ForegroundState.None:
                return false;
            case ForegroundState.Windowed:
                Watching = false;
                Streaming = false;
                return false;
            case ForegroundState.Fullscreen:
                break;
            default:
                throw new InvalidOperationException("Unhandled foreground state");
        }

        process = foreground.ProcessName(window);
        Watching = process != null && ContainsAny(process, AppSettings.Instance.WatchedProcessNames);

        // 'S' (Skip Intro) only makes sense for actual streaming services: something with a known
        // service name in its title, or Edge itself, since the Windows Store apps for these services
        // (Netflix, Prime Video, Disney+, etc.) are usually just an Edge WebView host under the hood
        // and don't always surface the service name in their title.
        Streaming = process != null
            && (process.Contains("edge", StringComparison.OrdinalIgnoreCase)
                || ContainsAny(foreground.Title(window), AppSettings.Instance.StreamingServiceNames));

        return !Watching && !Streaming;
    }

    // Which window took the pad away is otherwise invisible after the fact; logged only when it
    // changes, by process and window class (the title can hold personal data).
    private void LogBlockingWindowChange(nint blockingWindow, string? process)
    {
        if (blockingWindow == _blockingWindow)
            return;

        if (blockingWindow == 0)
            AppLog.Default.Info("FullscreenWatcher: controller input resumed");
        else
            AppLog.Default.Info($"FullscreenWatcher: controller input suspended for fullscreen window of {process ?? "an unreadable process"} (class {foreground.ClassName(blockingWindow)})");

        _blockingWindow = blockingWindow;
    }

    // Case-insensitive, ignoring blank and padded entries, without allocating per entry.
    private static bool ContainsAny(ReadOnlySpan<char> text, List<string> needles)
    {
        foreach (string needle in needles)
        {
            var trimmed = needle.AsSpan().Trim();
            if (!trimmed.IsEmpty && text.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
