using CommunityToolkit.Mvvm.ComponentModel;

namespace ControllerMagic;

// What the Settings window shows: the same pages, names and ranges as on Windows, but for the two
// settings that are about Windows itself.
internal sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly ControllerPoller _poller;

    public SettingsViewModel(AppSettings settings, ControllerPoller poller, Autostart autostart, IHidHide hiding)
    {
        _settings = settings;
        _poller = poller;

        Pages = [.. Enum.GetValues<SettingsPage>().Select(page => new PageViewModel(page, Rows(page, autostart, hiding)))];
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
        if (_settings.LastSettingsPage != newValue.Page)
            Change(s => s.LastSettingsPage = newValue.Page);
    }

    private void Change(Action<AppSettings> set)
    {
        set(_settings);
        _settings.RequestSave();
    }

    private IReadOnlyList<RowViewModel> Rows(SettingsPage page, Autostart autostart, IHidHide hiding) => page switch
    {
        SettingsPage.General =>
        [
            new ToggleRow("Start at login", () => autostart.IsOn, on => autostart.TrySet(on, _settings)),
            new ToggleRow(
                "Open taskbar apps on the cursor's screen",
                () => _settings.TaskbarAppsFollowCursor,
                on => Change(s => s.TaskbarAppsFollowCursor = on)),
        ],
        SettingsPage.GuideButton => [HidingRow(hiding)],
        SettingsPage.FullScreenApps =>
        [
            new ListRow("Keep receiving input from", () => _settings.WatchedProcessNames, items => Change(s => s.WatchedProcessNames = items)),
            new ListRow("'S' = Skip Intro on", () => _settings.StreamingServiceNames, items => Change(s => s.StreamingServiceNames = items)),
        ],
        _ => [.. SliderDefinition.On(page).Select(slider => new SliderRow(slider, _settings))],
    };

    private ToggleRow HidingRow(IHidHide hiding)
    {
        // Named after what HidHide does, as that is a Windows driver.
        const string Name = "Hide from other apps";
        return hiding.IsInstalled
            ? new ToggleRow(Name, () => _settings.UseHidHide, on => Change(s => s.UseHidHide = on))
            : new ToggleRow(Name, "Needs the installed Controller Magic package.");
    }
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
