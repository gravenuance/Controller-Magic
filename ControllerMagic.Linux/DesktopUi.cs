using Avalonia;
using Avalonia.Threading;

namespace ControllerMagic;

// What the tray menu or a signal asks the running copy to do.
internal enum Request
{
    TogglePause,
    Restart,
    Stop,
}

// The tray icon and the Settings window. They live on the thread that starts them, which Run keeps
// until Stop; ShowPaused and Stop can be called from any thread.
internal sealed class DesktopUi : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly TrayMenu _tray;
    private readonly Func<SettingsWindow> _createSettings;
    private SettingsWindow? _settingsWindow;

    private DesktopUi(AppSettings settings, ControllerPoller poller, Autostart autostart, Action<Request> ask)
    {
        _createSettings = () => new SettingsWindow(new SettingsViewModel(settings, poller, autostart), settings);
        _tray = new TrayMenu(OpenSettings, ask);
    }

    // Null where there is no desktop to show anything on; the controller works without.
    public static DesktopUi? TryStart(
        AppSettings settings, ControllerPoller poller, Autostart autostart, Action<Request> ask,
        UnhandledExceptionReporter reporter, AppLog log)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            log.Info("No desktop here (DISPLAY isn't set), so no tray icon and Settings window");
            return null;
        }

        try
        {
            AppBuilder.Configure<App>()
                .UseX11()
                .UseSkia()
                .UseHarfBuzz()
                // One small window: loading the graphics driver costs far more than it saves.
                .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software], WmClass = "controller-magic" })
                .SetupWithoutStarting();
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                reporter.ReportSurvivable(e.Exception);
                e.Handled = true;
            };
            return new DesktopUi(settings, poller, autostart, ask);
        }
        catch (Exception ex)
        {
            log.Error("Couldn't show the tray icon; the controller works without it", ex);
            return null;
        }
    }

    public void Run() => Dispatcher.UIThread.MainLoop(_stop.Token);

    public void ShowPaused(bool paused) => Dispatcher.UIThread.Post(() => _tray.ShowPaused(paused));

    public void Stop() => Dispatcher.UIThread.Post(() =>
    {
        // Saves what was changed last.
        _settingsWindow?.CloseForGood();
        _tray.Dispose();
        _stop.Cancel();
    });

    public void Dispose() => _stop.Dispose();

    private void OpenSettings() => (_settingsWindow ??= _createSettings()).ShowOrActivate();
}
