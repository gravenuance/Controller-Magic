using Xunit;

namespace ControllerMagic.Tests;

public sealed class GnomeWindowsTests
{
    private static readonly FocusedWindow Editor = new(
        Id: 7, ProcessId: 70, IsApp: true, Monitor: 1, IsFullscreen: false, Title: "", WindowClass: "");

    private static readonly FocusedWindow Video = Editor with { IsFullscreen = true, Title = "Netflix é", WindowClass = "firefox" };

    private readonly FakeShellExtension _shell = new();
    private readonly GnomeForegroundWindow _foreground;
    private readonly GnomeDesktopWindows _windows;

    public GnomeWindowsTests()
    {
        _foreground = new GnomeForegroundWindow(_shell, new ProcessNameCache(id => $"process {id}"));
        _windows = new GnomeDesktopWindows(_shell);
    }

    private (ForegroundState State, nint Window) Read() => (_foreground.Read(out nint window), window);

    [Fact]
    public void WithoutTheExtension_NothingIsKnown()
    {
        Assert.Equal((ForegroundState.None, (nint)0), Read());
        Assert.Null(_foreground.ProcessName(0));
        Assert.Equal(0, _windows.ForegroundWindow);
        Assert.Null(_windows.TaskbarMonitorUnderCursor());
        Assert.Null(_windows.TopLevelWindows());
        Assert.False(_windows.IsMinimized(7));
    }

    [Fact]
    public void FullscreenWindow_IsReportedWithItsProcessTitleAndClass()
    {
        _shell.Focus = Video;

        Assert.Equal((ForegroundState.Fullscreen, (nint)7), Read());
        Assert.Equal("process 70", _foreground.ProcessName(7));
        Assert.Equal("Netflix é", _foreground.Title(7).ToString());
        Assert.Equal("firefox", _foreground.ClassName(7));
    }

    // Otherwise the arrow keys of a closed video would stay on.
    [Fact]
    public void EmptyDesktop_IsNotFullscreen()
    {
        _shell.Focus = new FocusedWindow(0, 0, false, -1, false, "", "");

        Assert.Equal((ForegroundState.Windowed, (nint)0), Read());
    }

    [Fact]
    public void WindowThatIsNoLongerInFront_HasNoDetails()
    {
        _shell.Focus = Video with { Id = 8 };

        Assert.Null(_foreground.ProcessName(7));
        Assert.True(_foreground.Title(7).IsEmpty);
        Assert.Equal("unknown", _foreground.ClassName(7));
        Assert.Equal(WindowReadiness.NotYetShown, _windows.Readiness(7));
    }

    [Fact]
    public void ProcessTheShellCouldNotFind_HasNoName()
    {
        _shell.Focus = Video with { ProcessId = 0 };

        Assert.Null(_foreground.ProcessName(7));
    }

    [Fact]
    public void OnlyWindowsOfOtherApps_AreReadyToMove()
    {
        _shell.Focus = Editor;
        Assert.Equal(WindowReadiness.Ready, _windows.Readiness(7));

        _shell.Focus = Editor with { IsApp = false };
        Assert.Equal(WindowReadiness.NotAnAppWindow, _windows.Readiness(7));

        _shell.Focus = Editor with { ProcessId = Environment.ProcessId };
        Assert.Equal(WindowReadiness.NotAnAppWindow, _windows.Readiness(7));
    }

    [Fact]
    public void Cursor_CountsOnlyOnTheTaskbar()
    {
        _shell.Place = new CursorPlace(0, "DP-1", IsOnTaskbar: true);
        Assert.Equal((nint)0, _windows.TaskbarMonitorUnderCursor());

        _shell.Place = new CursorPlace(0, "DP-1", IsOnTaskbar: false);
        Assert.Null(_windows.TaskbarMonitorUnderCursor());
    }

    [Fact]
    public void Windows_AreKnownWithTheirScreenAndWhetherTheyAreMinimized()
    {
        _shell.Focus = Editor;
        _shell.Minimized = new() { [7] = false, [8] = true };

        Assert.Equal([7, 8], _windows.TopLevelWindows()!.Order());
        Assert.False(_windows.IsMinimized(7));
        Assert.True(_windows.IsMinimized(8));
        Assert.False(_windows.IsMinimized(9));
        Assert.Equal(1, _windows.MonitorOf(7));

        _windows.MoveToMonitor(7, 0);
        Assert.Equal([(7, 0)], _shell.Moves);
    }
}
