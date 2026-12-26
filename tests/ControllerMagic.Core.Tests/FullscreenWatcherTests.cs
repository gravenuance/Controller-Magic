using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

// The watched and streaming names are the settings' defaults.
public class FullscreenWatcherTests
{
    private readonly FakeTimeProvider _clock = new();
    private readonly FakeForegroundWindow _foreground = new();
    private readonly FullscreenWatcher _watcher;

    public FullscreenWatcherTests()
    {
        _watcher = new FullscreenWatcher(_clock, _foreground);
    }

    private bool CheckAgain(ForegroundState state, string? process = null, string title = "")
    {
        _foreground.State = state;
        _foreground.Process = process;
        _foreground.WindowTitle = title;
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        return _watcher.IsBlocked();
    }

    [Theory]
    [InlineData("eldenring", "ELDEN RING")]
    [InlineData(null, "Netflix")] // an unreadable process is taken for a game, whatever its title says
    public void IsBlocked_AnotherAppFullscreen_GivesItThePad(string? process, string title)
    {
        Assert.True(CheckAgain(ForegroundState.Fullscreen, process, title));
        Assert.False(_watcher.Watching);
        Assert.False(_watcher.Streaming);
    }

    [Theory]
    [InlineData("VLC", "film.mkv", true, false)]
    [InlineData("ApplicationFrameHost", "Netflix", false, true)]
    [InlineData("msedge", "Some page", false, true)]
    [InlineData("chrome", "Netflix - Google Chrome", true, true)]
    public void IsBlocked_WatchedOrStreamingFullscreen_KeepsThePad(string process, string title, bool watching, bool streaming)
    {
        Assert.False(CheckAgain(ForegroundState.Fullscreen, process, title));
        Assert.Equal(watching, _watcher.Watching);
        Assert.Equal(streaming, _watcher.Streaming);
    }

    [Fact]
    public void IsBlocked_FilmLeavesFullscreen_DropsItsShortcuts()
    {
        CheckAgain(ForegroundState.Fullscreen, "chrome", "Netflix");

        Assert.False(CheckAgain(ForegroundState.Windowed, "chrome", "Netflix"));
        Assert.False(_watcher.Watching);
        Assert.False(_watcher.Streaming);
    }

    [Fact]
    public void IsBlocked_NoWindowInFront_KeepsTheShortcutsButNotTheBlock()
    {
        CheckAgain(ForegroundState.Fullscreen, "chrome", "Netflix");
        Assert.False(CheckAgain(ForegroundState.None));
        Assert.True(_watcher.Watching);
        Assert.True(_watcher.Streaming);

        CheckAgain(ForegroundState.Fullscreen, "eldenring");
        Assert.False(CheckAgain(ForegroundState.None));
    }

    [Fact]
    public void IsBlocked_AskedAgainWithin100Ms_AnswersFromTheLastCheck()
    {
        CheckAgain(ForegroundState.Fullscreen, "eldenring");
        _foreground.State = ForegroundState.Windowed;
        _clock.Advance(TimeSpan.FromMilliseconds(99));

        bool tooSoon = _watcher.IsBlocked();
        int readsTooSoon = _foreground.Reads;
        _clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.True(tooSoon);
        Assert.Equal(1, readsTooSoon);
        Assert.False(_watcher.IsBlocked());
    }
}
