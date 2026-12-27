using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

public sealed class TaskbarClickFollowerTests
{
    private const nint CursorScreen = 1;
    private const nint OtherScreen = 2;
    private const nint OpenApp = 100;
    private const nint OtherOpenApp = 101;
    private const nint NewApp = 200;
    private const nint Splash = 201;
    private const nint Flyout = 300;

    private readonly FakeTimeProvider _clock = new();
    private readonly FakeDesktopWindows _desktop = new();
    private readonly TaskbarClickFollower _follower;

    public TaskbarClickFollowerTests()
    {
        _follower = new TaskbarClickFollower(_clock, _desktop);
        _desktop.AddWindow(OpenApp, OtherScreen);
        _desktop.AddWindow(OtherOpenApp, OtherScreen);
        _desktop.AddWindow(Flyout, CursorScreen, WindowReadiness.NotAnAppWindow);
    }

    private void ClickTaskbar()
    {
        _desktop.TaskbarUnderCursor = CursorScreen;
        _follower.OnControllerClick();
    }

    private void ClickDesktop()
    {
        _desktop.TaskbarUnderCursor = null;
        _follower.OnControllerClick();
    }

    private void Bring(nint window, TimeSpan after)
    {
        _clock.Advance(after);
        _desktop.ForegroundWindow = window;
        _follower.Tick();
    }

    private void Launch(nint window, nint screen, TimeSpan after)
    {
        _desktop.AddWindow(window, screen);
        Bring(window, after);
    }

    [Fact]
    public void Tick_AppLaunchedFromTheTaskbarOnAnotherScreen_MovesItToTheCursorsScreen()
    {
        ClickTaskbar();
        Launch(NewApp, OtherScreen, TimeSpan.FromSeconds(3));

        Assert.Equal([(NewApp, CursorScreen)], _desktop.Moves);
    }

    [Fact]
    public void Tick_AppLaunchedOnTheCursorsScreen_LeavesItWhereItIs()
    {
        ClickTaskbar();
        Launch(NewApp, CursorScreen, TimeSpan.FromSeconds(3));

        Assert.Empty(_desktop.Moves);
    }

    [Fact]
    public void Tick_SplashScreenThenMainWindow_MovesBoth()
    {
        ClickTaskbar();
        Launch(Splash, OtherScreen, TimeSpan.FromSeconds(1));
        Launch(NewApp, OtherScreen, TimeSpan.FromSeconds(4));

        Assert.Equal([(Splash, CursorScreen), (NewApp, CursorScreen)], _desktop.Moves);
    }

    [Fact]
    public void Tick_AppAppearingAfterTheLaunchWindow_LeavesItWhereItIs()
    {
        ClickTaskbar();
        Launch(NewApp, OtherScreen, TimeSpan.FromSeconds(11));

        Assert.Empty(_desktop.Moves);
    }

    [Fact]
    public void Tick_ClickOffTheTaskbar_MovesNothing()
    {
        ClickDesktop();
        Launch(NewApp, OtherScreen, TimeSpan.FromSeconds(1));

        Assert.Empty(_desktop.Moves);
    }

    [Fact]
    public void Tick_ClickElsewhereAfterTheTaskbar_StopsWatching()
    {
        ClickTaskbar();
        ClickDesktop();
        Launch(NewApp, OtherScreen, TimeSpan.FromSeconds(1));

        Assert.Empty(_desktop.Moves);
        Assert.False(_follower.IsArmed);
    }

    [Fact]
    public void Tick_OpenAppBroughtUpByTheClick_MovesItToTheCursorsScreen()
    {
        ClickTaskbar();
        Bring(OpenApp, TimeSpan.FromMilliseconds(50));

        Assert.Equal([(OpenApp, CursorScreen)], _desktop.Moves);
    }

    [Fact]
    public void Tick_SwitchingAppsAfterTheClickBroughtOneUp_LeavesTheNextOneAlone()
    {
        ClickTaskbar();
        Bring(OpenApp, TimeSpan.FromMilliseconds(50));
        Bring(OtherOpenApp, TimeSpan.FromMilliseconds(500));

        Assert.Equal([(OpenApp, CursorScreen)], _desktop.Moves);
        Assert.False(_follower.IsArmed);
    }

    [Fact]
    public void Tick_OpenAppComingUpLongAfterTheClick_LeavesItWhereItIs()
    {
        ClickTaskbar();
        Bring(OpenApp, TimeSpan.FromSeconds(2));

        Assert.Empty(_desktop.Moves);
    }

    [Fact]
    public void Tick_ClickMinimizedTheActiveApp_LeavesTheWindowWindowsActivatesNextAlone()
    {
        Bring(OpenApp, TimeSpan.Zero);
        ClickTaskbar();
        _desktop.Minimized.Add(OpenApp);
        Bring(OtherOpenApp, TimeSpan.FromMilliseconds(50));

        Assert.Empty(_desktop.Moves);
    }

    // GNOME's dock never takes the focus, so the app in use keeps it until the clicked one comes up.
    [Fact]
    public void Tick_AppInUseKeepsTheFocusDuringTheClick_MovesOnlyTheClickedOne()
    {
        Bring(OtherOpenApp, TimeSpan.Zero);
        ClickTaskbar();
        Bring(OtherOpenApp, TimeSpan.FromMilliseconds(8));
        Assert.Empty(_desktop.Moves);

        Bring(OpenApp, TimeSpan.FromMilliseconds(50));

        Assert.Equal([(OpenApp, CursorScreen)], _desktop.Moves);
    }

    [Fact]
    public void Tick_ClickedAppComesUpBeforeTheClickIsDealtWith_MovesIt()
    {
        Bring(OtherOpenApp, TimeSpan.Zero);
        _desktop.ComesToTheFrontWhileListed = OpenApp;
        ClickTaskbar();
        Bring(OpenApp, TimeSpan.FromMilliseconds(8));

        Assert.Equal([(OpenApp, CursorScreen)], _desktop.Moves);
    }

    // The focus as of the last tick, also when that tick was still following another click.
    [Fact]
    public void Tick_SecondClickOnTheTaskbar_StillLeavesTheAppInUseAlone()
    {
        ClickTaskbar();
        Launch(NewApp, OtherScreen, TimeSpan.FromSeconds(1));
        _desktop.MoveToMonitor(NewApp, OtherScreen);
        _desktop.Moves.Clear();

        ClickTaskbar();
        Bring(NewApp, TimeSpan.FromMilliseconds(8));

        Assert.Empty(_desktop.Moves);
    }

    // Every open window would pass for a launched one.
    [Fact]
    public void Tick_OpenWindowsUnknown_MovesNothing()
    {
        _desktop.WindowsCanBeListed = false;
        ClickTaskbar();
        Bring(OpenApp, TimeSpan.FromMilliseconds(50));

        Assert.False(_follower.IsArmed);
        Assert.Empty(_desktop.Moves);
    }

    [Fact]
    public void Tick_WindowStillRestoring_MovesItOnceShown()
    {
        _desktop.SetReadiness(OpenApp, WindowReadiness.NotYetShown);
        ClickTaskbar();
        Bring(OpenApp, TimeSpan.FromMilliseconds(20));
        Assert.Empty(_desktop.Moves);

        _desktop.SetReadiness(OpenApp, WindowReadiness.Ready);
        Bring(OpenApp, TimeSpan.FromMilliseconds(20));

        Assert.Equal([(OpenApp, CursorScreen)], _desktop.Moves);
    }

    [Fact]
    public void Tick_ShellFlyoutFirst_StillMovesTheAppThatFollows()
    {
        ClickTaskbar();
        Bring(Flyout, TimeSpan.FromMilliseconds(20));
        Bring(OpenApp, TimeSpan.FromMilliseconds(20));

        Assert.Equal([(OpenApp, CursorScreen)], _desktop.Moves);
    }

    [Fact]
    public void Relocate_CentredWindowBetweenEqualScreens_StaysCentred()
    {
        var moved = TaskbarClickFollower.Relocate(
            new Rectangle(2360, 216, 1000, 600), new Rectangle(1920, 0, 1920, 1032), new Rectangle(0, 0, 1920, 1032));

        Assert.Equal(new Rectangle(440, 216, 1000, 600), moved);
    }

    [Fact]
    public void Relocate_ToASmallerScreen_KeepsTheRelativeSpot()
    {
        var moved = TaskbarClickFollower.Relocate(
            new Rectangle(100, 100, 400, 200), new Rectangle(0, 0, 2000, 1000), new Rectangle(3000, 0, 1000, 500));

        Assert.Equal(new Rectangle(3000, 0, 400, 200), moved);
    }

    [Fact]
    public void Relocate_WindowLargerThanTheTarget_ShrinksToFitInside()
    {
        var moved = TaskbarClickFollower.Relocate(
            new Rectangle(0, 0, 2560, 1400), new Rectangle(0, 0, 2560, 1400), new Rectangle(2560, 100, 1920, 1032));

        Assert.Equal(new Rectangle(2560, 100, 1920, 1032), moved);
    }

    [Fact]
    public void Relocate_WindowNearTheEdge_ClampsIntoTheTarget()
    {
        var moved = TaskbarClickFollower.Relocate(
            new Rectangle(1700, 900, 400, 300), new Rectangle(0, 0, 1920, 1032), new Rectangle(1920, 0, 1920, 1032));

        Assert.Equal(new Rectangle(3440, 732, 400, 300), moved);
    }
}
