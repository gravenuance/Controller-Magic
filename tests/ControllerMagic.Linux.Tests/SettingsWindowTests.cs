using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Shape = Avalonia.Controls.Shapes.Shape;

namespace ControllerMagic.Tests;

public sealed class SettingsWindowTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cm-settings-").FullName;
    private readonly AppLog _log;
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;

    public SettingsWindowTests()
    {
        _log = new AppLog(Path.Combine(_dir, "app.log"), TimeProvider.System);
        _store = new SettingsStore(SettingsPath, legacyPath: null, TimeProvider.System, _log);
        _settings = _store.Load();
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private PadHiding Hiding(bool installed) => new(
        _ => "", installed ? typeof(SettingsWindowTests).Assembly.Location : Path.Combine(_dir, "missing"), Path.Combine(_dir, "hiding-record"));

    private string AutostartEntry => Path.Combine(_dir, "autostart", "controller-magic.desktop");

    public void Dispose()
    {
        _store.Dispose();
        _log.Flush();
        Directory.Delete(_dir, recursive: true);
    }

    private Task WithWindow(
        Action<SettingsWindow, SettingsViewModel> test, Action<ControllerPoller>? prepare = null, bool hidingIsInstalled = false) => HeadlessApp.Run(() =>
    {
        using var poller = LinuxPoller.Create(new UinputDesktopInput(_ => { }, _ => { }), new SoundServer(), new FakeShellExtension(), new PadHiding());
        prepare?.Invoke(poller);
        var model = new SettingsViewModel(_settings, poller, new Autostart(_dir, "/opt/controller-magic", _log), Hiding(hidingIsInstalled));
        var window = new SettingsWindow(model, _settings);
        window.ShowOrActivate();
        try
        {
            test(window, model);
        }
        finally
        {
            window.CloseForGood();
        }
    });

    private static void Press(Window window, Key key) => window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().First(control => AutomationProperties.GetName(control) == name);

    private static void Show(SettingsWindow window, SettingsViewModel model, SettingsPage page)
    {
        model.SelectedPage = model.Pages[(int)page];
        window.UpdateLayout();
    }

    private static string? FocusedName(Window window) =>
        window.FocusManager.GetFocusedElement() is StyledElement focused ? AutomationProperties.GetName(focused) : null;

    [Fact]
    public Task Opening_ShowsEverySavedValue_AndChangesNone()
    {
        _settings.StickDeadZone = 9000;
        _settings.TouchpadSpeed = 2900;
        _settings.ControllerIdleOffMinutes = 0;
        _settings.TaskbarAppsFollowCursor = false;
        _settings.WatchedProcessNames = ["vlc", "mpv"];
        string before = System.Text.Json.JsonSerializer.Serialize(_settings);

        return WithWindow((window, model) =>
        {
            foreach (var page in Enum.GetValues<SettingsPage>())
                Show(window, model, page);
            Show(window, model, SettingsPage.General);

            Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(_settings));
            Assert.Equal(9000, Named<ValueSlider>(window, "Deadzone").Value);
            Assert.Equal(2900, Named<ValueSlider>(window, "Touchpad speed").Value);
            Assert.False(Named<SwitchButton>(window, "Open taskbar apps on the cursor's screen").IsChecked);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToList();
            Assert.Contains("9000 / 32767", texts);
            Assert.Contains("Never", texts);
            Assert.Contains("mpv", texts);
        });
    }

    [Fact]
    public Task Opening_IsAsTallAsTheTallestPage_WhicheverIsShown() => WithWindow((window, model) =>
    {
        double height = window.Height;
        foreach (var page in Enum.GetValues<SettingsPage>())
        {
            Show(window, model, page);
            Assert.True(window.PageArea.Extent.Height <= window.PageArea.Viewport.Height, $"{page} scrolls");
        }

        Assert.Equal(360, height);
    });

    // A selected page's name is bold, the widest it gets.
    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public Task Navigation_HasRoomForEveryPageName(double scaling) => WithWindow((window, model) =>
    {
        window.SetRenderScaling(scaling);
        var cut = new List<string>();
        foreach (var page in model.Pages)
        {
            Show(window, model, page.Page);
            var name = window.Nav.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == page.Title);
            if (name.TextLayout.TextLines.Any(line => line.HasCollapsed))
                cut.Add(page.Title);
        }

        Assert.Empty(cut);
    });

    [Fact]
    public Task StatusDot_IsRound()
    {
        ControllerPoller? poller = null;
        return WithWindow((window, model) =>
        {
            Ellipse Dot() => Assert.IsType<Ellipse>(
                Assert.Single(window.StatusRow.GetVisualDescendants().OfType<Shape>(), shape => shape.IsEffectivelyVisible));

            Assert.Equal(new Size(8, 8), Dot().Bounds.Size);
            Assert.Same(Tokens.Muted, Dot().Fill);

            poller!.IsControllerConnected = true;
            model.RefreshStatus();
            window.UpdateLayout();
            Assert.Same(Tokens.Good, Dot().Fill);
        }, created => poller = created);
    }

    [Fact]
    public Task ArrowKeys_MoveThroughThePagesFromTheStart_AndThePageIsRemembered() => WithWindow((window, model) =>
    {
        Press(window, Key.Down);
        Press(window, Key.Down);

        Assert.Equal(SettingsPage.Mouse, model.SelectedPage.Page);
        Assert.Equal(SettingsPage.Mouse, _settings.LastSettingsPage);
        Assert.Equal([SettingsPage.Mouse], model.Pages.Where(page => page.IsShown).Select(page => page.Page));
    });

    [Fact]
    public Task Slider_TakesKeysClicksAndScreenReaders() => WithWindow((window, model) =>
    {
        Show(window, model, SettingsPage.Mouse);
        var slider = Named<ValueSlider>(window, "Deadzone");
        slider.Focus();

        Press(window, Key.Right);
        Assert.Equal(4100, _settings.StickDeadZone);
        Press(window, Key.Down);
        Assert.Equal(4000, _settings.StickDeadZone);

        var end = slider.TranslatePoint(new Point(slider.Bounds.Width - 1, 10), window)!.Value;
        window.MouseDown(end, MouseButton.Left);
        Assert.Equal(10000, _settings.StickDeadZone);
        window.MouseMove(new Point(0, end.Y));
        window.MouseUp(new Point(0, end.Y), MouseButton.Left);
        Assert.Equal(0, _settings.StickDeadZone);
        window.MouseMove(end);
        Assert.Equal(0, _settings.StickDeadZone);

        var peer = ControlAutomationPeer.CreatePeerForElement(slider);
        var announced = new List<object?>();
        peer.PropertyChanged += (_, e) => announced.Add(e.NewValue);
        Assert.IsAssignableFrom<IRangeValueProvider>(peer).SetValue(20000);
        Assert.Equal(10000, _settings.StickDeadZone);
        Press(window, Key.Left);
        Assert.Equal([10000.0, 9900.0], announced);
    });

    [Fact]
    public Task StartAtLogin_WritesAndRemovesTheEntry() => WithWindow((window, _) =>
    {
        var button = Named<SwitchButton>(window, "Start at login");
        button.Focus();

        Press(window, Key.Space);
        window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        Assert.True(File.Exists(AutostartEntry));
        Assert.True(_settings.RunAtStartup);

        Press(window, Key.Space);
        window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        Assert.False(File.Exists(AutostartEntry));
        Assert.False(_settings.RunAtStartup);

        // Also at the next start, which would switch it on if it were the first.
        new Autostart(_dir, "/opt/controller-magic", _log).Initialize(_settings);
        Assert.False(File.Exists(AutostartEntry));
    });

    [Fact]
    public Task StartAtLogin_ThatCantBeChanged_GoesBack() => WithWindow((window, _) =>
    {
        // A file where the folder should be.
        File.WriteAllText(Path.Combine(_dir, "autostart"), "");
        var button = Named<SwitchButton>(window, "Start at login");

        button.IsChecked = true;

        Assert.False(button.IsChecked);
        Assert.False(_settings.RunAtStartup);
    });

    [Fact]
    public Task Hiding_WithoutThePackage_CantBeSwitchedOnAndSaysSo() => WithWindow((window, model) =>
    {
        Show(window, model, SettingsPage.GuideButton);
        var button = Named<SwitchButton>(window, "Hide from other apps");

        Assert.False(button.IsEffectivelyEnabled);
        Assert.Equal("Needs the installed Controller Magic package.", AutomationProperties.GetHelpText(button));
    });

    [Fact]
    public Task Hiding_WithThePackage_SwitchesTheSetting() => WithWindow((window, model) =>
    {
        Show(window, model, SettingsPage.GuideButton);
        var button = Named<SwitchButton>(window, "Hide from other apps");
        bool before = _settings.UseHidHide;

        button.IsChecked = true;

        Assert.False(before);
        Assert.True(_settings.UseHidHide);
    }, hidingIsInstalled: true);

    [Fact]
    public Task List_AddsWithEnter_AndRemovesWithDeleteKeepingTheFocusInTheList()
    {
        _settings.WatchedProcessNames = ["firefox", "vlc"];
        return WithWindow((window, model) =>
        {
            Show(window, model, SettingsPage.FullScreenApps);
            var box = Named<TextBox>(window, "Add entry");
            box.Focus();

            window.KeyTextInput(" mpv ");
            Press(window, Key.Enter);
            window.KeyTextInput("VLC");
            Press(window, Key.Enter);
            Assert.Equal(["firefox", "vlc", "mpv"], _settings.WatchedProcessNames);
            Assert.True(string.IsNullOrEmpty(box.Text));
            Assert.True(box.IsFocused);

            Named<Button>(window, "Remove vlc").Focus();
            Press(window, Key.Delete);
            Assert.Equal(["firefox", "mpv"], _settings.WatchedProcessNames);
            Assert.Equal("Remove mpv", FocusedName(window));
            Press(window, Key.Enter);
            Assert.Equal(["firefox"], _settings.WatchedProcessNames);
            Assert.Equal("Add entry", FocusedName(window));
        });
    }

    [Fact]
    public Task Escape_HidesTheWindowAndSaves_AndItShowsNewValuesNextTime() => WithWindow((window, model) =>
    {
        Named<SwitchButton>(window, "Open taskbar apps on the cursor's screen").IsChecked = false;
        Press(window, Key.Escape);

        Assert.False(window.IsVisible);
        Assert.Contains("\"TaskbarAppsFollowCursor\": false", File.ReadAllText(SettingsPath), StringComparison.Ordinal);

        _settings.ScrollDeadZone = 1234;
        _settings.StreamingServiceNames = ["Arte"];
        window.ShowOrActivate();
        Assert.True(window.IsVisible);
        Assert.Equal(1234, model.Pages[(int)SettingsPage.Deadzones].Rows.OfType<SliderRow>().First().Value);
        Show(window, model, SettingsPage.FullScreenApps);
        Assert.NotNull(Named<Button>(window, "Remove Arte"));
    });

    [Fact]
    public Task Dragging_MovesTheWindowOnlyFromOutsideTheCards() => WithWindow((window, model) =>
    {
        Show(window, model, SettingsPage.FullScreenApps);
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).ToList();

        Assert.True(SettingsWindow.CanDragFrom(window.TitleBar));
        Assert.True(SettingsWindow.CanDragFrom(window.PageArea));
        Assert.True(SettingsWindow.CanDragFrom(texts.Single(text => text.Text == "Controller Magic")));
        Assert.False(SettingsWindow.CanDragFrom(texts.Single(text => text.Text == "FULL-SCREEN APPS")));
        Assert.False(SettingsWindow.CanDragFrom(texts.Single(text => text.Text == "'S' = Skip Intro on")));
        Assert.False(SettingsWindow.CanDragFrom(texts.Single(text => text.Text == "firefox")));
    });

    [Fact]
    public Task Stopping_SavesWhatWasChangedLast() => HeadlessApp.Run(() =>
    {
        using var poller = LinuxPoller.Create(new UinputDesktopInput(_ => { }, _ => { }), new SoundServer(), new FakeShellExtension(), new PadHiding());
        using var ui = new DesktopUi(_settings, poller, new Autostart(_dir, "/opt/controller-magic", _log), Hiding(installed: false), _ => { }, new FakeOverlayScreen(), new FakeShellExtension());
        ui.OpenSettings();
        var window = ui.SettingsWindow!;
        Show(window, (SettingsViewModel)window.DataContext!, SettingsPage.Mouse);
        Named<ValueSlider>(window, "Deadzone").Value = 1234;

        ui.Stop();
        Dispatcher.UIThread.RunJobs();

        Assert.False(window.IsVisible);
        Assert.Contains("\"StickDeadZone\": 1234", File.ReadAllText(SettingsPath), StringComparison.Ordinal);
    });

    [Fact]
    public Task Status_FollowsTheController()
    {
        ControllerPoller? poller = null;
        return WithWindow((window, model) =>
        {
            Assert.Equal("No controller detected", model.Status);
            Assert.False(model.IsConnected);

            poller!.IsControllerConnected = true;
            model.RefreshStatus();
            Assert.True(model.IsConnected);
        }, created => poller = created);
    }
}
