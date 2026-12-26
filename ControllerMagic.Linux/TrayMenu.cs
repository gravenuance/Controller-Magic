using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ControllerMagic;

// The tray icon and its menu, with the Windows version's items. The desktop draws both; Ubuntu does it
// through the app indicator extension it comes with.
internal sealed class TrayMenu : IDisposable
{
    private const string Text = "Controller Magic";
    private const string PausedText = "Controller Magic (paused)";

    // The desktop shows them smaller; the rest is for screens with a higher scale.
    private const int IconPixels = 32;

    private readonly Bitmap _pauseIcon = MenuIcon("Pause");
    private readonly Bitmap _resumeIcon = MenuIcon("Resume");
    private readonly Bitmap _settingsIcon = MenuIcon("General");
    private readonly Bitmap _restartIcon = MenuIcon("Restart");
    private readonly Bitmap _exitIcon = MenuIcon("Close");
    private readonly TrayIcon _icon;

    public TrayMenu(Action openSettings, Action<Request> ask)
    {
        PauseItem = Item("Pause", _pauseIcon, () => ask(Request.TogglePause));
        Menu =
        [
            Item("Settings...", _settingsIcon, openSettings),
            PauseItem,
            new NativeMenuItemSeparator(),
            Item("Restart", _restartIcon, () => ask(Request.Restart)),
            Item("Exit", _exitIcon, () => ask(Request.Stop)),
        ];

        using var icon = AssetLoader.Open(new Uri("avares://controller-magic/Assets/controller.ico"));
        _icon = new TrayIcon { Icon = new WindowIcon(icon), ToolTipText = Text, Menu = Menu, IsVisible = true };
        // A double click on Ubuntu, as on Windows.
        _icon.Clicked += (_, _) => openSettings();
        // Only this puts it on the screen.
        TrayIcon.SetIcons(Application.Current!, [_icon]);
    }

    internal NativeMenu Menu { get; }

    internal NativeMenuItem PauseItem { get; }

    internal string? ToolTipText => _icon.ToolTipText;

    public void ShowPaused(bool paused)
    {
        PauseItem.Header = paused ? "Resume" : "Pause";
        PauseItem.Icon = paused ? _resumeIcon : _pauseIcon;
        _icon.ToolTipText = paused ? PausedText : Text;
    }

    public void Dispose()
    {
        TrayIcon.SetIcons(Application.Current!, null);
        _icon.Dispose();
        _pauseIcon.Dispose();
        _resumeIcon.Dispose();
        _settingsIcon.Dispose();
        _restartIcon.Dispose();
        _exitIcon.Dispose();
    }

    private static NativeMenuItem Item(string text, Bitmap icon, Action onClick)
    {
        var item = new NativeMenuItem(text) { Icon = icon };
        item.Click += (_, _) => onClick();
        return item;
    }

    // The menu is light or dark with the desktop, and this colour reads on both.
    private static Bitmap MenuIcon(string name) => ControllerMagic.Icon.ToBitmap(name, Tokens.Muted, IconPixels);
}
