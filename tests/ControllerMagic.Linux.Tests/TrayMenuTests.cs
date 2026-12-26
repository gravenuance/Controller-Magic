using Avalonia.Controls;
using Xunit;

namespace ControllerMagic.Tests;

public class TrayMenuTests
{
    private static void Click(NativeMenuItemBase item) => ((INativeMenuItemExporterEventsImplBridge)item).RaiseClicked();

    [Fact]
    public Task Menu_HasTheWindowsVersionsItems_AndEachAsksForItsOwnThing() => HeadlessApp.Run(() =>
    {
        var asked = new List<string>();
        using var tray = new TrayMenu(() => asked.Add("settings"), request => asked.Add(request.ToString()));
        var items = tray.Menu.Items.OfType<NativeMenuItem>().Where(item => item is not NativeMenuItemSeparator).ToList();

        Assert.Equal(["Settings...", "Pause", "Restart", "Exit"], items.Select(item => item.Header));
        Assert.IsType<NativeMenuItemSeparator>(tray.Menu.Items[2]);
        Assert.All(items, item => Assert.NotNull(item.Icon));

        foreach (var item in items)
            Click(item);
        Assert.Equal(["settings", "TogglePause", "Restart", "Stop"], asked);
    });

    [Fact]
    public Task ShowPaused_OffersResumeUntilItRunsAgain() => HeadlessApp.Run(() =>
    {
        using var tray = new TrayMenu(() => { }, _ => { });
        var pauseIcon = tray.PauseItem.Icon;

        tray.ShowPaused(true);
        Assert.Equal("Resume", tray.PauseItem.Header);
        Assert.Equal("Controller Magic (paused)", tray.ToolTipText);
        Assert.NotSame(pauseIcon, tray.PauseItem.Icon);

        tray.ShowPaused(false);
        Assert.Equal("Pause", tray.PauseItem.Header);
        Assert.Equal("Controller Magic", tray.ToolTipText);
        Assert.Same(pauseIcon, tray.PauseItem.Icon);
    });
}
