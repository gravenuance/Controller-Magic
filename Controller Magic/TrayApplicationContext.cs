using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Microsoft.Win32;

namespace ControllerMagic
{
    internal sealed class TrayApplicationContext : ApplicationContext
    {
        // Segoe MDL2 Assets glyphs - gear, refresh arrows, plain X, pause, play - rendered to small bitmaps
        // for the space to the left of each context-menu item. ToolStripItem doesn't dispose its
        // own Image, so these are tracked and disposed alongside the tray icon below.
        private const char GearGlyph = '';
        private const char RefreshGlyph = '';
        private const char CancelGlyph = '';
        private const char PauseGlyph = '';
        private const char PlayGlyph = '';

        private const string TrayText = "Controller Magic";
        private const string PausedTrayText = "Controller Magic (paused)";

        private readonly NotifyIcon _trayIcon;
        private readonly ToolStripMenuItem _pauseItem;
        private readonly ToolStripMenuItem _settingsItem;
        private readonly ToolStripMenuItem _restartItem;
        private readonly ToolStripMenuItem _exitItem;
        private readonly ControllerPoller _controllerPoller;
        private readonly KeyboardOverlayForm _overlay;
        private readonly SoundToast _soundToast = new();
        // The menu's icons, drawn for the DPI of the screen it last opened on.
        private Bitmap[] _menuIcons = [];
        private int _menuIconDpi;
        private readonly ResourceUsageMonitor _resourceMonitor;
        private readonly SingleWindow<SettingsForm> _settings;

        public TrayApplicationContext()
        {
            _trayIcon = new NotifyIcon
            {
                Icon = Theme.AppIcon,
                Text = TrayText,
                Visible = true
            };

            var menu = new ContextMenuStrip();

            _settingsItem = new ToolStripMenuItem("Settings...", null, OnSettingsClick);
            _pauseItem = new ToolStripMenuItem("Pause", null, OnPauseClick);
            _restartItem = new ToolStripMenuItem("Restart", null, OnRestartClick);
            _exitItem = new ToolStripMenuItem("Exit", null, OnExitClick);

            menu.Items.Add(_settingsItem);
            menu.Items.Add(_pauseItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_restartItem);
            menu.Items.Add(_exitItem);
            menu.Opening += (_, _) => ScaleMenuIcons(menu);

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += OnSettingsClick;

            _controllerPoller = WindowsPoller.Create();
            // Once now, and again each time the menu opens.
            ScaleMenuIcons(menu);
            _controllerPoller.KeyboardModeChanged += OnKeyboardModeChanged;
            _controllerPoller.PassthroughNoticeRaised += OnPassthroughNotice;
            _controllerPoller.SoundOutputChanged += OnSoundOutputChanged;
            _controllerPoller.VolumeChanged += OnVolumeChanged;
            _controllerPoller.DaisywheelKeyTyped += OnDaisywheelKeyTyped;

            _overlay = new KeyboardOverlayForm(_controllerPoller, TimeProvider.System);
            // Stays hidden until keyboard mode opens, but BeginInvoke needs its handle from the start.
            _ = _overlay.Handle;

            _resourceMonitor = new ResourceUsageMonitor(TimeSpan.FromMinutes(10));
            _settings = new SingleWindow<SettingsForm>(CreateSettingsForm);

            // Last: its events land on _overlay, so a press before this point would find it null.
            _controllerPoller.Start();

            // Raised on this thread: SystemEvents' hidden window lives on the first STA subscriber.
            SystemEvents.SessionEnded += OnSessionEnded;

            // Startup-task housekeeping (migrating a legacy Run-key install, defaulting startup to
            // on for a first-ever run) spawns schtasks.exe - run it in the background instead of
            // delaying the tray icon's appearance on it.
            _ = InitializeStartupAsync();
        }

        // Runs EnsureMigratedAsync every launch (migrates a legacy Run key and re-points a stale
        // startup task at this exe), then - once, ever, the first time the app starts - defaults
        // startup to on, no prompt. SetEnabledAsync falls back to the Run key if the task can't be
        // registered, so this never needs elevation. Resumes on the UI thread so it can't race
        // Settings editing the same AppSettings instance; nothing awaits it, so it logs its own
        // failures.
        private static async Task InitializeStartupAsync()
        {
            try
            {
                await StartupHelper.EnsureMigratedAsync(AppSettings.Instance.RunAtStartup).ConfigureAwait(true);

                if (AppSettings.Instance.HasInitializedStartup)
                    return;

                AppSettings.Instance.HasInitializedStartup = true;
                await StartupHelper.SetEnabledAsync(true).ConfigureAwait(true);
                AppSettings.Instance.RunAtStartup = true;
                AppSettings.Instance.Save();
            }
            catch (Exception ex)
            {
                AppLog.Default.Error("Startup-task setup failed", ex);
            }
        }

        // The menu opens at the cursor, whose screen may be scaled differently from the last one.
        private void ScaleMenuIcons(ContextMenuStrip menu)
        {
            int dpi = Dpi.OfMonitorAt(Cursor.Position);
            menu.ImageScalingSize = new Size(Dpi.Scale(MenuIconSize, dpi), Dpi.Scale(MenuIconSize, dpi));
            if (dpi == _menuIconDpi)
                return;

            var old = _menuIcons;
            // In the order the items below take them; the last two are the pause item's.
            char[] glyphs = [GearGlyph, RefreshGlyph, CancelGlyph, PauseGlyph, PlayGlyph];
            _menuIcons = [.. glyphs.Select(glyph => CreateMenuIcon(glyph, dpi))];
            _menuIconDpi = dpi;
            _settingsItem.Image = _menuIcons[0];
            _restartItem.Image = _menuIcons[1];
            _exitItem.Image = _menuIcons[2];
            ShowPauseIcon();
            foreach (var icon in old)
                icon.Dispose();
        }

        private void ShowPauseIcon() => _pauseItem.Image = _menuIcons[_controllerPoller.Paused ? 4 : 3];

        private const int MenuIconSize = 16;

        // Renders a single icon-font glyph onto a small transparent bitmap, sized and centered to
        // match the space WinForms reserves to the left of a ToolStripMenuItem's text (a plain
        // 16x16 at 96 DPI covers it with a touch of breathing room). Palette.Ink keeps it legible against the
        // dark-mode menu background from Application.SetColorMode in Program.cs.
        internal static Bitmap CreateMenuIcon(char glyph, int dpi)
        {
            int size = Dpi.Scale(MenuIconSize, dpi);
            var bitmap = new Bitmap(size, size);
            bitmap.SetResolution(Dpi.Default, Dpi.Default);

            using var g = Graphics.FromImage(bitmap);
            using var brush = new SolidBrush(Palette.Ink);
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString(glyph.ToString(), Theme.At(Theme.IconFont, dpi), brush, new RectangleF(0, 0, size, size), format);

            return bitmap;
        }

        private void OnKeyboardModeChanged(bool enabled)
        {
            long requestedAt = TimeProvider.System.GetTimestamp();
            if (_overlay.InvokeRequired)
            {
                _overlay.BeginInvoke(new Action(() => HandleKeyboardModeChanged(enabled, requestedAt)));
            }
            else
            {
                HandleKeyboardModeChanged(enabled, requestedAt);
            }
        }

        private void OnDaisywheelKeyTyped(char letter) => _overlay.BeginInvoke(() => _overlay.EchoKey(letter));

        private void OnSoundOutputChanged(SoundOutput? output) =>
            _overlay.BeginInvoke(() => _soundToast.ShowMessage(SoundMessage.ForOutput(output)));

        private void OnVolumeChanged(VolumeLevel? level) =>
            _overlay.BeginInvoke(() => _soundToast.ShowMessage(SoundMessage.ForVolume(level)));

        private void OnPassthroughNotice(PassthroughNotice notice)
        {
            string text = notice switch
            {
                PassthroughNotice.TurnedOffBySafetyCutoff => "Use HidHide was turned off: too many window handles in use.",
                _ => throw new ArgumentOutOfRangeException(nameof(notice), notice, null),
            };

            _overlay.BeginInvoke(() => _trayIcon.ShowBalloonTip(10_000, "Controller Magic", text, ToolTipIcon.Info));
        }

        private void HandleKeyboardModeChanged(bool enabled, long requestedAt)
        {
            if (!enabled)
            {
                _overlay.HideKeyboard();
                return;
            }

            PositionOverlayOnActiveMonitor(_overlay);
            _overlay.ShowKeyboard();
            _ = _overlay.VerifyVisibleAsync(TimeProvider.System.GetElapsedTime(requestedAt));
        }

        private static void PositionOverlayOnActiveMonitor(LayeredForm form)
        {
            var cursorPos = Cursor.Position;
            var activeScreen = Screen.FromPoint(cursorPos);
            var bounds = activeScreen.WorkingArea;

            // Sized for that screen first, so it is centred on the size it will have.
            form.ScaleTo(Dpi.OfMonitorAt(cursorPos));
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(
                bounds.X + (bounds.Width - form.Width) / 2,
                bounds.Y + (bounds.Height - form.Height) / 2
            );
        }

        private void OnSettingsClick(object? sender, EventArgs e) => _settings.ShowOrActivate();

        // Not saved: a restart always comes back running.
        private void OnPauseClick(object? sender, EventArgs e)
        {
            bool paused = !_controllerPoller.Paused;
            _controllerPoller.Paused = paused;
            AppLog.Default.Info(paused ? "Paused from the tray" : "Resumed from the tray");

            _pauseItem.Text = paused ? "Resume" : "Pause";
            ShowPauseIcon();
            _trayIcon.Text = paused ? PausedTrayText : TrayText;
        }

        // Diagnostic pair for the same handle-exhaustion investigation as
        // GamepadPassthroughController.ApplyTransition: repeated show/hide cycles show whether
        // the kept-alive settings window leaks.
        private SettingsForm CreateSettingsForm()
        {
            ResourceUsageMonitor.LogSnapshot("before-settings-open");
            var form = new SettingsForm(_controllerPoller);
            form.VisibleChanged += (_, _) => ResourceUsageMonitor.LogSnapshot(form.Visible ? "settings-shown" : "settings-hidden");
            return form;
        }

        // Program relaunches once shutdown has finished and the single-instance lock is free.
        public bool RestartRequested { get; private set; }

        private void OnRestartClick(object? sender, EventArgs e)
        {
            RestartRequested = true;
            ExitThread();
        }

        private void OnExitClick(object? sender, EventArgs e)
        {
            ExitThread();
        }

        // Windows ends the process soon after this returns, without the message loop ever
        // unwinding, so the uncloak has to run here and now.
        private void OnSessionEnded(object? sender, SessionEndedEventArgs e)
        {
            AppLog.Default.Info($"Session ending ({e.Reason}); shutting down");
            ExitThread();
        }

        protected override void ExitThreadCore()
        {
            SystemEvents.SessionEnded -= OnSessionEnded;
            // First: closing flushes its pending save and stops its timer reading the poller.
            _settings.Close();
            _controllerPoller.KeyboardModeChanged -= OnKeyboardModeChanged;
            _controllerPoller.PassthroughNoticeRaised -= OnPassthroughNotice;
            _controllerPoller.SoundOutputChanged -= OnSoundOutputChanged;
            _controllerPoller.VolumeChanged -= OnVolumeChanged;
            _controllerPoller.DaisywheelKeyTyped -= OnDaisywheelKeyTyped;
            _controllerPoller.Stop();
            _controllerPoller.Dispose();

            _resourceMonitor.Dispose();

            _overlay?.Close();
            _soundToast.Close();

            _trayIcon.Visible = false;
            _trayIcon.Dispose();

            base.ExitThreadCore();
        }

        // ExitThreadCore already disposes these eagerly (so the tray icon vanishes immediately on
        // Exit, without waiting for the message loop to fully unwind) and Dispose() on an
        // already-disposed NotifyIcon/Form is a safe no-op, so this is a belt-and-suspenders
        // guarantee for any disposal path that doesn't go through ExitThreadCore first, rather
        // than something expected to normally run first.
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.SessionEnded -= OnSessionEnded;
                _settings.Dispose();
                _trayIcon.Dispose();
                _overlay?.Dispose();
                _soundToast.Dispose();
                foreach (var icon in _menuIcons)
                    icon.Dispose();
                _resourceMonitor.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
