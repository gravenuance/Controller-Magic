using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Logging;
using Avalonia.Threading;

namespace ControllerMagic;

// What the tray menu or a signal asks the running copy to do.
internal enum Request
{
    TogglePause,
    Restart,
    Stop,
}

// The tray icon, the Settings window, the keyboard wheel and the sound messages. They live on the thread
// that starts them, which Run keeps until Stop; ShowPaused, TryShowSettings, Stop and the poller's events come from any thread.
internal sealed class DesktopUi : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly TrayMenu _tray;
    private readonly Func<SettingsWindow> _createSettings;
    private readonly ControllerPoller _poller;
    private readonly IOverlayScreen _overlays;
    private readonly IShellExtension _shell;
    private SettingsWindow? _settingsWindow;
    private KeyboardWheelWindow? _wheel;
    private SoundToast? _soundToast;
    private volatile bool _stopped;

    // Kept, as Xlib calls it for as long as the app runs.
    private static XIOErrorHandler? _onScreenLost;

    internal DesktopUi(
        AppSettings settings, ControllerPoller poller, Autostart autostart, IHidHide hiding, Action<Request> ask,
        IOverlayScreen overlays, IShellExtension shell)
    {
        _poller = poller;
        _overlays = overlays;
        _shell = shell;
        _createSettings = () => new SettingsWindow(new SettingsViewModel(settings, poller, autostart, hiding), settings);
        _tray = new TrayMenu(OpenSettings, ask);

        poller.KeyboardModeChanged += OnKeyboardModeChanged;
        poller.DaisywheelKeyTyped += OnDaisywheelKeyTyped;
        poller.SoundOutputChanged += OnSoundOutputChanged;
        poller.VolumeChanged += OnVolumeChanged;
    }

    // Null where there is no desktop to show anything on; the controller works without.
    public static DesktopUi? TryStart(
        AppSettings settings, ControllerPoller poller, Autostart autostart, IHidHide hiding, Action<Request> ask,
        IShellExtension shell, UnhandledExceptionReporter reporter, AppLog log)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            log.Info("No desktop here (DISPLAY isn't set), so no tray icon and Settings window");
            return null;
        }

        X11OverlayScreen? overlays = null;
        try
        {
            Logger.Sink = new AvaloniaLog(log);
            AppBuilder.Configure<App>()
                .UseX11()
                .UseSkia()
                .UseHarfBuzz()
                // A few small windows: loading the graphics driver costs far more than it saves.
                .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software], WmClass = "controller-magic" })
                .SetupWithoutStarting();
            SaveWhenTheScreenIsLost(settings, log);
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                reporter.ReportSurvivable(e.Exception);
                e.Handled = true;
            };
            overlays = new X11OverlayScreen();
            var ui = new DesktopUi(settings, poller, autostart, hiding, ask, overlays, shell);
            overlays = null;
            return ui;
        }
        catch (Exception ex)
        {
            log.Error("Couldn't show the tray icon; the controller works without it", ex);
            return null;
        }
        finally
        {
            overlays?.Dispose();
        }
    }

    public void Run() => Dispatcher.UIThread.MainLoop(_stop.Token);

    public void ShowPaused(bool paused) => Dispatcher.UIThread.Post(() => _tray.ShowPaused(paused));

    // For a second start. False while the app is closing.
    public bool TryShowSettings()
    {
        PostUnlessStopped(OpenSettings);
        return !_stopped;
    }

    public void Stop() => Dispatcher.UIThread.Post(() =>
    {
        _stopped = true;
        _poller.KeyboardModeChanged -= OnKeyboardModeChanged;
        _poller.DaisywheelKeyTyped -= OnDaisywheelKeyTyped;
        _poller.SoundOutputChanged -= OnSoundOutputChanged;
        _poller.VolumeChanged -= OnVolumeChanged;
        try
        {
            // Saves what was changed last.
            _settingsWindow?.CloseForGood();
            _wheel?.Close();
            _soundToast?.Close();
        }
        finally
        {
            try
            {
                _tray.Dispose();
            }
            finally
            {
                // Whatever went wrong before it, or the app would never end.
                _stop.Cancel();
            }
        }
    });

    public void Dispose()
    {
        _overlays.Dispose();
        _stop.Dispose();
    }

    // Drops what comes in behind Stop, when the windows are closed.
    private void PostUnlessStopped(Action action) => Dispatcher.UIThread.Post(() =>
    {
        if (!_stopped)
            action();
    });

    private void OnKeyboardModeChanged(bool enabled)
    {
        string? screen = enabled ? CursorsScreen() : null;
        PostUnlessStopped(() =>
        {
            if (enabled)
                (_wheel ??= new KeyboardWheelWindow(_overlays, () => OverlayFrame.Of(_poller), TimeProvider.System)).ShowWheel(screen);
            else
                _wheel?.HideWheel();
        });
    }

    private void OnDaisywheelKeyTyped(char letter) => PostUnlessStopped(() => _wheel?.EchoKey(letter));

    private void OnSoundOutputChanged(SoundOutput? output) => ShowMessage(SoundMessage.ForOutput(output));

    private void OnVolumeChanged(VolumeLevel? level) => ShowMessage(SoundMessage.ForVolume(level));

    private void ShowMessage(SoundMessage message)
    {
        string? screen = CursorsScreen();
        PostUnlessStopped(() => (_soundToast ??= new SoundToast(_overlays)).ShowMessage(message, screen));
    }

    // Asked on the thread that raised the event, as the windows' thread shouldn't wait for the desktop.
    private string? CursorsScreen() => _shell.Cursor()?.Connector;

    // Xlib ends the app right after this, which it does when the X server crashes or ends before the app.
    private static void SaveWhenTheScreenIsLost(AppSettings settings, AppLog log)
    {
        _onScreenLost = _ =>
        {
            log.Error("The connection to the screen is lost, which ends the app");
            settings.FlushPendingSave();
            log.Flush();
            return 0;
        };
        XSetIOErrorHandler(_onScreenLost);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int XIOErrorHandler(nint display);

    [DllImport("libX11.so.6")]
    private static extern nint XSetIOErrorHandler(XIOErrorHandler handler);

    internal SettingsWindow? SettingsWindow => _settingsWindow;

    internal KeyboardWheelWindow? Wheel => _wheel;

    internal void OpenSettings() => (_settingsWindow ??= _createSettings()).ShowOrActivate();
}
