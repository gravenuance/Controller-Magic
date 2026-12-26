using CommunityToolkit.Mvvm.ComponentModel;

namespace ControllerMagic;

// What the Settings window shows: the same pages, names and ranges as on Windows, but for the two
// settings that are about Windows itself.
internal sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly ControllerPoller _poller;

    public SettingsViewModel(AppSettings settings, ControllerPoller poller, Autostart autostart)
    {
        _settings = settings;
        _poller = poller;

        Pages = [.. Enum.GetValues<SettingsPage>().Select(page => new PageViewModel(page, Rows(page, autostart)))];
        SelectedPage = Pages.First(page => page.Page == settings.LastSettingsPage);
        RefreshStatus();
    }

    public IReadOnlyList<PageViewModel> Pages { get; }

    [ObservableProperty]
    public partial PageViewModel SelectedPage { get; set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsConnected { get; private set; }

    // For when the kept-alive window is shown again.
    public void Refresh()
    {
        RefreshStatus();
        foreach (var row in Pages.SelectMany(page => page.Rows))
            row.Refresh();
    }

    public void RefreshStatus()
    {
        IsConnected = _poller.IsControllerConnected;
        Status = _poller.ControllerStatusText;
    }

    partial void OnSelectedPageChanged(PageViewModel oldValue, PageViewModel newValue)
    {
        if (oldValue is not null)
            oldValue.IsShown = false;
        newValue.IsShown = true;
        if (_settings.LastSettingsPage == newValue.Page)
            return;

        _settings.LastSettingsPage = newValue.Page;
        _settings.RequestSave();
    }

    private IReadOnlyList<RowViewModel> Rows(SettingsPage page, Autostart autostart) => page switch
    {
        SettingsPage.General =>
        [
            new ToggleRow("Start at login", () => autostart.IsOn, on => autostart.TrySet(on, _settings)),
            new ToggleRow(
                "Open taskbar apps on the cursor's screen",
                () => _settings.TaskbarAppsFollowCursor,
                on =>
                {
                    _settings.TaskbarAppsFollowCursor = on;
                    _settings.RequestSave();
                }),
        ],
        // Named after what HidHide does, as that is a Windows driver.
        SettingsPage.GuideButton => [new ToggleRow("Hide from other apps", "Not available on Linux yet.")],
        SettingsPage.FullScreenApps =>
        [
            new ListRow("Keep receiving input from", () => _settings.WatchedProcessNames, items =>
            {
                _settings.WatchedProcessNames = items;
                _settings.RequestSave();
            }),
            new ListRow("'S' = Skip Intro on", () => _settings.StreamingServiceNames, items =>
            {
                _settings.StreamingServiceNames = items;
                _settings.RequestSave();
            }),
        ],
        _ => [.. SliderDefinition.All.Where(slider => slider.Page == page).Select(slider => new SliderRow(slider, _settings))],
    };
}

// One page; every page is built once and kept, and selecting one only toggles which is shown.
internal sealed partial class PageViewModel(SettingsPage page, IReadOnlyList<RowViewModel> rows) : ObservableObject
{
    public SettingsPage Page { get; } = page;

    public string Title { get; } = SettingsPages.Title(page);

    public string Caption { get; } = SettingsPages.Title(page).ToUpperInvariant();

    public IReadOnlyList<RowViewModel> Rows { get; } = rows;

    [ObservableProperty]
    public partial bool IsShown { get; set; }
}
