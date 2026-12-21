namespace ControllerMagic
{
    internal sealed partial class SettingsForm : Form
    {
        // Bundles a Slider with the get/set/format/visualization glue needed to keep it in sync
        // with AppSettings, so adding another slider is one AddSlider(...) call.
        private sealed class SliderSetting
        {
            public required Slider Slider { get; init; }
            public required Label Readout { get; init; }
            public required Func<int> Get { get; init; }
            public required Action<int> Set { get; init; }
            public required Func<int, string> FormatReadout { get; init; }
            public required Action RequestSave { get; init; }
            public CurvePreview? Curve { get; init; }
            public Func<int, double, double>? CurveFn { get; init; }
            public RadialGauge? Gauge { get; init; }
            public Func<int, double>? GaugeFraction { get; init; }

            // What the slider last showed, so reshowing the window redraws only a changed value.
            private int? _shown;

            public void RefreshFromSettings()
            {
                int value = Math.Clamp(Get(), Slider.Minimum, Slider.Maximum);
                if (value == _shown)
                    return;
                Slider.Value = value;
                Readout.Text = FormatReadout(value);
                UpdateViz();
                _shown = value;
            }

            public void Commit()
            {
                Set(Slider.Value);
                RequestSave();
                Readout.Text = FormatReadout(Slider.Value);
                UpdateViz();
                _shown = Slider.Value;
            }

            private void UpdateViz()
            {
                if (Curve != null && CurveFn != null)
                {
                    int v = Slider.Value;
                    Curve.CurveFn = t => CurveFn(v, t);
                    Curve.Redraw();
                }
                if (Gauge != null && GaugeFraction != null)
                    Gauge.Fraction = GaugeFraction(Slider.Value);
            }
        }

        private const int OuterMargin = 16;
        private const int CardPadding = 14;
        private const int VizWidth = 64;
        private const int VizHeight = 34;
        private const int VizGap = 10;
        private const int ToggleRowGap = 10;

        // Row height is the preview's, so every slider row is one line of the same height.
        private const int SliderRowStep = VizHeight + 4;

        private sealed record SliderRow(CardPanel Card, int Y, Label Name, Slider Slider, Label Readout, Control? Viz, string WidestReadout);

        private readonly List<SliderRow> _sliderRows = [];

        private readonly ControllerPoller _poller;
        private readonly System.Windows.Forms.Timer _statusTimer;
        private readonly ToolTip _toolTip = new();
        private readonly UiOperationRunner _operations = new(AppLog.Default);

        // Each control's refresh for when the kept-alive window is shown again.
        private readonly List<Action> _onShown = [];

        // Every page is built once and kept; selecting one only toggles which card is visible.
        private readonly Dictionary<SettingsPage, CardPanel> _pages = [];
        private readonly SettingsPage[] _pageOrder = Enum.GetValues<SettingsPage>();

        private int _layoutY;
        private int _nextTabIndex;
        private int _tallestPage;
        private CardPanel? _card;
        private SettingsPage _cardPage;
        private int _cardY;

        private NavList? _nav;
        private Panel? _pageHost;
        private SettingsPage _shownPage;

        internal SettingsPage ShownPage => _shownPage;

        private Panel? _statusDot;
        private Label? _statusLabel;
        private Label? _reconnectIcon;
        private ToggleSwitch? _hidHideToggle;

        private const string WarningGlyph = "\uE7BA";
        private const string ReconnectHint = "Turn your controller off and on to finish hiding it. With several connected, do this for each.";

        // The system changes the window asks for, replaceable so tests never reach UAC, schtasks or the drivers.
        internal Func<bool, Task<bool>> SetStartupEnabled { get; set; }
        internal Func<CancellationToken, Task<DriverStatus>> DetectDriverStatus { get; set; }
        internal Func<DriverStatus, IProgress<string>?, CancellationToken, Task<InstallResult>> InstallDrivers { get; set; }
        internal Func<Task> RefreshDriverStatus { get; set; }

        // Each re-show within this skips spawning schtasks and probing the drivers again.
        private static readonly TimeSpan SystemCheckFreshFor = TimeSpan.FromMinutes(1);
        private readonly RecentCheck _startupCheck = new(TimeProvider.System, SystemCheckFreshFor);
        private readonly RecentCheck _driversCheck = new(TimeProvider.System, SystemCheckFreshFor);

        internal SettingsForm(ControllerPoller poller)
        {
            _poller = poller;
            SetStartupEnabled = enabled => StartupHelper.SetEnabledAsync(enabled);
            DetectDriverStatus = _poller.DetectDriverStatusAsync;
            InstallDrivers = DriverInstaller.InstallAsync;
            RefreshDriverStatus = _poller.RefreshDriverStatusAsync;

            InitializeComponent();
            Icon = Theme.AppIcon;

            _statusTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _statusTimer.Tick += (_, __) => RefreshStatus();

            BuildLayout();
        }

        // A borderless form gets no native shadow by default; CS_DROPSHADOW gives it the same
        // soft native shadow a normal window has, instead of looking like it's pasted flat onto
        // the desktop.
        protected override CreateParams CreateParams
        {
            get
            {
                const int CS_DROPSHADOW = 0x00020000;
                var cp = base.CreateParams;
                cp.ClassStyle |= CS_DROPSHADOW;
                return cp;
            }
        }

        private void BuildLayout()
        {
            EnableDragging(this);

            var titleBar = BuildTitleBar();
            BuildStatusRow();
            BuildBody();

            BeginCard(SettingsPage.General);
            AddStartupToggle();
            AddToggle(
                "Open taskbar apps on the cursor's screen",
                () => AppSettings.Instance.TaskbarAppsFollowCursor,
                value => AppSettings.Instance.TaskbarAppsFollowCursor = value);
            EndCard();

            BeginCard(SettingsPage.GuideButton);
            AddHidHideToggle();
            EndCard();

            BeginCard(SettingsPage.Mouse);
            AddSlider(
                name: "Deadzone",
                range: AppSettings.StickDeadZoneRange,
                get: () => AppSettings.Instance.StickDeadZone,
                set: v => AppSettings.Instance.StickDeadZone = v,
                formatReadout: v => $"{v} / 32767",
                gaugeFraction: v => v / (double)AppSettings.StickDeadZoneRange.Max);
            AddSlider(
                name: "Sensitivity",
                range: AppSettings.StickSensitivityRange,
                get: () => AppSettings.StickSensitivityRange.ToSlider(AppSettings.Instance.StickSensitivity),
                set: v => AppSettings.Instance.StickSensitivity = AppSettings.StickSensitivityRange.FromSlider(v),
                formatReadout: v => (v / 1000f).ToString("0.000"));
            AddSlider(
                name: "Acceleration curve",
                range: AppSettings.StickAccelPowerRange,
                get: () => AppSettings.StickAccelPowerRange.ToSlider(AppSettings.Instance.StickAccelPower),
                set: v => AppSettings.Instance.StickAccelPower = AppSettings.StickAccelPowerRange.FromSlider(v),
                formatReadout: v => (v / 10f).ToString("0.0"),
                curveFn: (v, t) => Math.Pow(t, v / 10.0));
            AddSlider(
                name: "Speed ramp-up",
                range: AppSettings.StickRampSecondsRange,
                get: () => AppSettings.StickRampSecondsRange.ToSlider(AppSettings.Instance.StickRampSeconds),
                set: v => AppSettings.Instance.StickRampSeconds = AppSettings.StickRampSecondsRange.FromSlider(v),
                formatReadout: v => (v / 100f).ToString("0.00") + "s",
                curveFn: (v, t) =>
                {
                    double seconds = v / 100.0;
                    return ControllerPoller.ComputeHoldRamp(t * seconds, seconds);
                });
            AddSlider(
                name: "Touchpad speed",
                range: AppSettings.TouchpadSpeedRange,
                get: () => AppSettings.Instance.TouchpadSpeed,
                set: v => AppSettings.Instance.TouchpadSpeed = v,
                formatReadout: v => $"{v} px",
                gaugeFraction: v => (v - AppSettings.TouchpadSpeedRange.Min) /
                    (double)(AppSettings.TouchpadSpeedRange.Max - AppSettings.TouchpadSpeedRange.Min));
            EndCard();

            BeginCard(SettingsPage.Deadzones);
            AddSlider(
                name: "Scroll",
                range: AppSettings.ScrollDeadZoneRange,
                get: () => AppSettings.Instance.ScrollDeadZone,
                set: v => AppSettings.Instance.ScrollDeadZone = v,
                formatReadout: v => v.ToString());
            AddSlider(
                name: "Keyboard",
                range: AppSettings.KeyboardDeadZoneRange,
                get: () => AppSettings.Instance.KeyboardDeadZone,
                set: v => AppSettings.Instance.KeyboardDeadZone = v,
                formatReadout: v => v.ToString());
            EndCard();

            BeginCard(SettingsPage.Controller);
            AddSlider(
                name: "Turn off when idle",
                range: AppSettings.ControllerIdleOffMinutesRange,
                get: () => AppSettings.Instance.ControllerIdleOffMinutes,
                set: v => AppSettings.Instance.ControllerIdleOffMinutes = v,
                formatReadout: v => v == 0 ? "Never" : $"{v} min");
            EndCard();

            BeginCard(SettingsPage.FullScreenApps);
            AddChipField(
                "Keep receiving input from",
                () => AppSettings.Instance.WatchedProcessNames,
                items => AppSettings.Instance.WatchedProcessNames = items);
            AddChipField(
                "'S' = Skip Intro on",
                () => AppSettings.Instance.StreamingServiceNames,
                items => AppSettings.Instance.StreamingServiceNames = items);
            EndCard();

            LayoutSliderRows();
            FitBody();
            ShowInitialPage();

            // Tab order: navigation, then the page, then Close last.
            titleBar.TabIndex = Controls.Count;

            RefreshStatus();
        }

        // ============ chrome ============

        private Panel BuildTitleBar()
        {
            const int barHeight = 40;
            var bar = new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(ClientSize.Width, barHeight),
                BackColor = Theme.TitlebarBg,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            bar.Paint += (_, e) =>
            {
                using var pen = new Pen(Theme.Line);
                e.Graphics.DrawLine(pen, 0, bar.Height - 1, bar.Width, bar.Height - 1);
            };

            var glyph = new Label
            {
                Text = "\U0001F3AE",
                AutoSize = false,
                Size = new Size(24, 24),
                Location = new Point(14, 8),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = Theme.EmojiFont,
            };
            var name = new Label
            {
                Text = "Controller Magic",
                AutoSize = true,
                Location = new Point(44, 12),
                Font = Theme.UiFontBold,
                ForeColor = Theme.Ink,
            };
            var close = new GlyphButton
            {
                Text = "✕",
                Size = new Size(28, 28),
                Location = new Point(ClientSize.Width - 38, 6),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                ForeColor = Theme.Muted,
                HoverColor = Theme.Ink,
                FocusColor = Theme.Accent,
                Font = Theme.GlyphFont,
                AccessibleName = "Close",
            };
            close.Click += (_, __) => Close();
            CancelButton = close;

            // These must be children of bar, not siblings added straight to the form: WinForms
            // z-orders earlier-added siblings on top, so bar (added first, opaque) would paint
            // over glyph/name/close and hide them entirely if they weren't nested inside it.
            bar.Controls.Add(glyph);
            bar.Controls.Add(name);
            bar.Controls.Add(close);
            Controls.Add(bar);

            EnableDragging(bar);

            _layoutY = barHeight;
            return bar;
        }

        private void BuildStatusRow()
        {
            const int rowHeight = 34;
            var row = new Panel
            {
                Location = new Point(0, _layoutY),
                Size = new Size(ClientSize.Width, rowHeight),
                BackColor = Theme.Surface,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            row.Paint += (_, e) =>
            {
                using var pen = new Pen(Theme.Line);
                e.Graphics.DrawLine(pen, 0, row.Height - 1, row.Width, row.Height - 1);
            };

            _statusDot = new Panel
            {
                Size = new Size(8, 8),
                Location = new Point(16, 13),
                BackColor = Theme.Muted,
            };
            _statusDot.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var b = new SolidBrush(_statusDot.BackColor);
                e.Graphics.FillEllipse(b, 0, 0, _statusDot.Width, _statusDot.Height);
            };

            _statusLabel = new Label
            {
                Text = "Checking…",
                AutoSize = true,
                Location = new Point(31, 9),
                Font = Theme.UiFontBold,
                ForeColor = Theme.Muted,
            };

            row.Controls.Add(_statusDot);
            row.Controls.Add(_statusLabel);
            Controls.Add(row);

            EnableDragging(row);

            _layoutY += rowHeight;
        }

        private void RefreshStatus()
        {
            if (_statusLabel == null || _statusDot == null) return;

            bool connected = _poller.IsControllerConnected;
            Color dotColor = connected ? Theme.Good : Theme.Muted;
            // Assigning a different colour repaints the dot; the same one must not, as this ticks every 500 ms.
            if (_statusDot.BackColor != dotColor)
                _statusDot.BackColor = dotColor;
            _statusLabel.Text = _poller.ControllerStatusText;
            _statusLabel.ForeColor = connected ? Theme.Ink : Theme.Muted;

            RefreshReconnectIcon();
        }

        private void RefreshReconnectIcon()
        {
            if (_reconnectIcon == null || _hidHideToggle == null) return;

            bool show = AppSettings.Instance.UseHidHide && _poller.HidHideReconnectNeeded;
            if (_reconnectIcon.Visible == show)
                return;
            _reconnectIcon.Visible = show;
            // The icon can't take focus, so the switch carries the hint for keyboard and screen-reader users.
            _hidHideToggle.AccessibleDescription = show ? ReconnectHint : null;
        }

        // ============ navigation and pages ============

        private void BuildBody()
        {
            _pageHost = new Panel
            {
                Location = new Point(Theme.NavWidth, _layoutY),
                Size = new Size(ClientSize.Width - Theme.NavWidth, 0),
                BackColor = Theme.Bg,
                AccessibleName = "Settings page",
            };
            EnableDragging(_pageHost);

            _nav = new NavList
            {
                Location = new Point(0, _layoutY),
                Width = Theme.NavWidth,
                TabIndex = 0,
                AccessibleName = "Settings pages",
            };
            _nav.SetItems([.. _pageOrder.Select(page => new NavList.Item(SettingsPages.Title(page), SettingsPages.Glyph(page)))]);
            _nav.SelectedIndex = Array.IndexOf(_pageOrder, AppSettings.Instance.LastSettingsPage);

            Controls.Add(_nav);
            Controls.Add(_pageHost);
        }

        // Window height is the tallest page, so none scrolls; a screen too short for that scrolls the page area instead.
        private void FitBody()
        {
            if (_nav == null || _pageHost == null) return;

            int chrome = _layoutY + Height - ClientSize.Height;
            int workArea = Screen.FromPoint(Cursor.Position).WorkingArea.Height;
            var fit = SettingsWindowFit.Compute(Math.Max(_tallestPage, NavList.ContentHeight(_pageOrder.Length)), chrome, workArea);

            ClientSize = new Size(ClientSize.Width, _layoutY + fit.BodyHeight);
            _nav.Height = fit.BodyHeight;
            _pageHost.Height = fit.BodyHeight;
            if (fit.Scrolls)
            {
                // Pages are laid out to the full width, so keep the scrollbar from also adding a horizontal one.
                _pageHost.HorizontalScroll.Enabled = false;
                _pageHost.HorizontalScroll.Visible = false;
                _pageHost.AutoScroll = true;
            }
        }

        private void ShowInitialPage()
        {
            if (_nav == null) return;

            _shownPage = _pageOrder[_nav.SelectedIndex];
            foreach (var (page, card) in _pages)
                card.Visible = page == _shownPage;

            // Subscribed only now, so building the window doesn't count as the user picking a page.
            _nav.SelectedIndexChanged += (_, __) => OnPageSelected();
        }

        private void OnPageSelected()
        {
            if (_nav == null || _pageHost == null) return;

            var page = _pageOrder[_nav.SelectedIndex];
            if (page == _shownPage)
                return;

            _pages[page].Visible = true;
            _pages[_shownPage].Visible = false;
            _shownPage = page;
            _pageHost.AutoScrollPosition = Point.Empty;

            AppSettings.Instance.LastSettingsPage = page;
            RequestSave();
        }

        // ============ cards ============

        private void BeginCard(SettingsPage page)
        {
            string title = SettingsPages.Title(page);
            _card = new CardPanel
            {
                Location = new Point(OuterMargin, OuterMargin),
                Width = ClientSize.Width - Theme.NavWidth - OuterMargin * 2,
                AccessibleName = title,
            };
            _cardPage = page;
            _cardY = CardPadding;

            var head = new Label
            {
                Text = title.ToUpperInvariant(),
                AutoSize = true,
                Location = new Point(CardPadding, _cardY),
                Font = Theme.CaptionFont,
                ForeColor = Theme.Muted,
            };
            _card.Controls.Add(head);
            _cardY += 22;
        }

        private void EndCard()
        {
            if (_card == null || _pageHost == null) return;
            _card.Height = _cardY + CardPadding - 4;
            _pageHost.Controls.Add(_card);
            _pages.Add(_cardPage, _card);
            _tallestPage = Math.Max(_tallestPage, _card.Height + OuterMargin * 2);
            _card = null;
        }

        // ============ controls ============

        private void AddSlider(
            string name, SettingRange range,
            Func<int> get, Action<int> set, Func<int, string> formatReadout,
            Func<int, double, double>? curveFn = null,
            Func<int, double>? gaugeFraction = null)
        {
            if (_card == null) throw new InvalidOperationException("AddSlider called outside a card");

            var nameLabel = new Label
            {
                Text = name,
                AutoSize = true,
                Font = Theme.UiFontBold,
                ForeColor = Theme.Ink,
            };
            _card.Controls.Add(nameLabel);

            var readout = new Label
            {
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                Font = Theme.MonoFont,
                ForeColor = Theme.Accent,
            };
            _card.Controls.Add(readout);

            var slider = new Slider
            {
                Minimum = range.Min,
                Maximum = range.Max,
                TabIndex = _nextTabIndex++,
                AccessibleName = name,
            };
            _card.Controls.Add(slider);

            CurvePreview? curve = null;
            RadialGauge? gauge = null;
            if (curveFn != null)
            {
                curve = new CurvePreview { Size = new Size(VizWidth, VizHeight) };
                _card.Controls.Add(curve);
            }
            else if (gaugeFraction != null)
            {
                gauge = new RadialGauge { Size = new Size(VizWidth, VizHeight) };
                _card.Controls.Add(gauge);
            }

            string widestReadout = WiderText(formatReadout(range.Min), formatReadout(range.Max), readout.Font);
            _sliderRows.Add(new SliderRow(_card, _cardY, nameLabel, slider, readout, (Control?)curve ?? gauge, widestReadout));
            _cardY += SliderRowStep;

            var setting = new SliderSetting
            {
                Slider = slider,
                Readout = readout,
                Get = get,
                Set = set,
                FormatReadout = formatReadout,
                RequestSave = RequestSave,
                Curve = curve,
                CurveFn = curveFn,
                Gauge = gauge,
                GaugeFraction = gaugeFraction,
            };
            setting.RefreshFromSettings();
            slider.Scroll += (_, __) => setting.Commit();
            _onShown.Add(setting.RefreshFromSettings);
        }

        private static string WiderText(string a, string b, Font font) =>
            TextRenderer.MeasureText(a, font).Width >= TextRenderer.MeasureText(b, font).Width ? a : b;

        // One pass once every row exists, so names, sliders and values stay in the same columns on every page.
        private void LayoutSliderRows()
        {
            if (_sliderRows.Count == 0)
                return;

            int labelWidth = _sliderRows.Max(row => row.Name.PreferredWidth);
            int readoutWidth = _sliderRows.Max(row => TextRenderer.MeasureText(row.WidestReadout, row.Readout.Font).Width);

            foreach (var row in _sliderRows)
            {
                var columns = SliderRowLayout.Compute(
                    CardPadding, row.Card.Width - CardPadding * 2, labelWidth, readoutWidth, VizWidth, VizGap);
                row.Name.Location = new Point(columns.LabelX, CentredIn(row.Y, row.Name.PreferredHeight));
                row.Slider.Bounds = new Rectangle(columns.SliderX, CentredIn(row.Y, 20), columns.SliderWidth, 20);
                row.Readout.Bounds = new Rectangle(columns.ReadoutX, CentredIn(row.Y, 16), columns.ReadoutWidth, 16);
                row.Viz?.Location = new Point(columns.VizX, row.Y);
            }
        }

        private static int CentredIn(int rowY, int height) => rowY + (VizHeight - height) / 2;

        private void AddStartupToggle()
        {
            if (_card == null) throw new InvalidOperationException("AddStartupToggle called outside a card");

            var title = new Label
            {
                Text = "Start with Windows",
                AutoSize = true,
                Location = new Point(CardPadding, _cardY + 3),
                Font = Theme.UiFontBold,
                ForeColor = Theme.Ink,
            };

            // AppSettings' last-known value shows immediately - it's already in memory, no I/O
            // needed - rather than blocking dialog construction on a schtasks.exe query. A
            // background reconciliation below corrects it if the real OS state disagrees (e.g. the
            // scheduled task was removed outside the app).
            var toggle = new ToggleSwitch
            {
                Checked = AppSettings.Instance.RunAtStartup,
                TabIndex = _nextTabIndex++,
                AccessibleName = "Start with Windows",
            };
            toggle.Location = new Point(_card.Width - CardPadding - toggle.Width, _cardY);

            toggle.Toggled += (_, __) => _ = _operations.RunAsync(
                "changing Start with Windows",
                _ => ApplyStartupChoiceAsync(toggle),
                _ =>
                {
                    if (!toggle.IsDisposed)
                        toggle.Checked = AppSettings.Instance.RunAtStartup;
                });

            _card.Controls.Add(title);
            _card.Controls.Add(toggle);

            _cardY += toggle.Height;

            // A click that lands before the query returns wins over the (by then stale) query result.
            bool userChanged = false;
            toggle.Toggled += (_, __) => userChanged = true;
            _onShown.Add(() =>
            {
                // A change still being applied from before the hide sets the real state itself.
                if (toggle.Busy)
                    return;
                userChanged = false;
                toggle.Checked = AppSettings.Instance.RunAtStartup;
                if (_startupCheck.IsFresh)
                    return;
                _ = _operations.RunAsync(
                    "checking Start with Windows",
                    ct => ReconcileStartupToggleAsync(toggle, () => userChanged, _startupCheck, ct),
                    _ => { });
            });
        }

        // A plain on/off setting that applies as soon as it's saved.
        private void AddToggle(string name, Func<bool> get, Action<bool> set)
        {
            if (_card == null) throw new InvalidOperationException("AddToggle called outside a card");

            _cardY += ToggleRowGap;
            var title = new Label
            {
                Text = name,
                AutoSize = true,
                Location = new Point(CardPadding, _cardY + 3),
                Font = Theme.UiFontBold,
                ForeColor = Theme.Ink,
            };

            var toggle = new ToggleSwitch
            {
                Checked = get(),
                TabIndex = _nextTabIndex++,
                AccessibleName = name,
            };
            toggle.Location = new Point(_card.Width - CardPadding - toggle.Width, _cardY);
            toggle.Toggled += (_, __) =>
            {
                set(toggle.Checked);
                RequestSave();
            };

            _card.Controls.Add(title);
            _card.Controls.Add(toggle);
            _cardY += toggle.Height;

            _onShown.Add(() => toggle.Checked = get());
        }

        // Busy until schtasks finishes, so rapid clicks can't run overlapping changes. Not cancelled
        // on close: the user's choice still gets applied and saved. A change that didn't take (e.g. the
        // elevation prompt was declined) is not saved and the switch goes back to the saved value.
        internal async Task ApplyStartupChoiceAsync(ToggleSwitch toggle)
        {
            bool wanted = toggle.Checked;
            toggle.Busy = true;
            _startupCheck.Invalidate();
            try
            {
                if (await SetStartupEnabled(wanted).ConfigureAwait(true))
                {
                    AppSettings.Instance.RunAtStartup = wanted;
                    RequestSave();
                }
                else if (!toggle.IsDisposed)
                {
                    toggle.Checked = AppSettings.Instance.RunAtStartup;
                }
            }
            finally
            {
                if (!toggle.IsDisposed)
                    toggle.Busy = false;
            }
        }

        // Display only: a query that fails transiently must never switch startup off or save anything.
        private static async Task ReconcileStartupToggleAsync(
            ToggleSwitch toggle, Func<bool> userChanged, RecentCheck check, CancellationToken ct)
        {
            bool actuallyEnabled = await StartupHelper.IsEnabledAsync(ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested || toggle.IsDisposed || toggle.Busy || userChanged())
                return;

            toggle.Checked = actuallyEnabled;
            check.MarkCompleted();
        }

        private const string HidHideNeedsDriversText = "Needs HidHide - connect to the internet to install.";

        private void AddHidHideToggle()
        {
            if (_card == null) throw new InvalidOperationException("AddHidHideToggle called outside a card");

            var title = new Label
            {
                Text = "Use HidHide",
                AutoSize = true,
                Location = new Point(CardPadding, _cardY + 3),
                Font = Theme.UiFontBold,
                ForeColor = Theme.Ink,
            };

            // Starts disabled/unchecked-looking until the background driver probe below decides
            // whether it can be turned on at all - unlike the startup toggle, there's no cheap
            // last-known value to show immediately (installing a driver isn't a fire-and-forget
            // background correction the way a scheduled task toggle is).
            var toggle = new ToggleSwitch
            {
                Checked = AppSettings.Instance.UseHidHide,
                Enabled = false,
                TabIndex = _nextTabIndex++,
                AccessibleName = "Use HidHide",
            };
            toggle.Location = new Point(_card.Width - CardPadding - toggle.Width, _cardY);

            // Beside the name while the controller still needs a reconnect to be fully hidden.
            var reconnectIcon = new Label
            {
                Text = WarningGlyph,
                AutoSize = true,
                Location = new Point(CardPadding + title.PreferredWidth + 4, _cardY + 4),
                Font = Theme.IconFont,
                ForeColor = Theme.Accent,
                Visible = false,
                AccessibleName = ReconnectHint,
            };
            _toolTip.SetToolTip(reconnectIcon, ReconnectHint);
            _reconnectIcon = reconnectIcon;
            _hidHideToggle = toggle;

            // Status shares the toggle's row, bounded to the gap between name (and icon) and switch; a long
            // one is cut with an ellipsis and shown whole in a tooltip rather than running under the switch.
            int statusX = reconnectIcon.Left + reconnectIcon.PreferredWidth + VizGap;
            var status = new Label
            {
                Text = "Checking...",
                AutoSize = false,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleRight,
                Bounds = new Rectangle(statusX, _cardY, Math.Max(0, toggle.Left - VizGap - statusX), toggle.Height),
                Font = Theme.CaptionFont,
                ForeColor = Theme.Muted,
            };
            _card.Controls.Add(title);
            _card.Controls.Add(reconnectIcon);
            _card.Controls.Add(status);
            _card.Controls.Add(toggle);
            _cardY += toggle.Height + 2;

            void ShowStatus(string text)
            {
                if (status.IsDisposed)
                    return;
                status.Text = text;
                _toolTip.SetToolTip(status, text);
            }

            toggle.Toggled += (_, __) => _ = _operations.RunAsync(
                "changing Use HidHide",
                ct => OnHidHideToggledAsync(toggle, ShowStatus, ct),
                text =>
                {
                    if (!toggle.IsDisposed)
                        toggle.Checked = AppSettings.Instance.UseHidHide;
                    ShowStatus(text);
                });

            _onShown.Add(() =>
            {
                if (toggle.Busy)
                    return;
                toggle.Checked = AppSettings.Instance.UseHidHide;
                if (!_driversCheck.IsFresh)
                    _ = _operations.RunAsync("checking the HidHide driver", ct => ReconcileHidHideToggleAsync(toggle, ShowStatus, ct), ShowStatus);
            });
        }

        // Busy for the whole change, so a second click can't start a second driver install.
        private async Task OnHidHideToggledAsync(ToggleSwitch toggle, Action<string> showStatus, CancellationToken ct)
        {
            toggle.Busy = true;
            try
            {
                await ApplyHidHideChoiceAsync(toggle, showStatus, ct).ConfigureAwait(true);
            }
            finally
            {
                if (!toggle.IsDisposed)
                    toggle.Busy = false;
            }
        }

        internal async Task ApplyHidHideChoiceAsync(ToggleSwitch toggle, Action<string> showStatus, CancellationToken ct)
        {
            _driversCheck.Invalidate();
            if (!toggle.Checked)
            {
                SaveUseHidHide(false);
                showStatus(string.Empty);
                return;
            }

            var driverStatus = await DetectDriverStatus(ct).ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();
            if (driverStatus.HidHideInstalled)
            {
                SaveUseHidHide(true);
                showStatus(string.Empty);
                return;
            }

            // Progress reports are posted to the UI thread and can arrive after the window closed.
            var progress = new Progress<string>(text =>
            {
                if (!ct.IsCancellationRequested)
                    showStatus(text);
            });

            // Not the window's token: hiding the window must not abandon an install the user already
            // approved in UAC, or the save below would never run. ct only guards the UI updates.
            var result = await InstallDrivers(driverStatus, progress, CancellationToken.None).ConfigureAwait(true);

            // Saved even if the window has closed meanwhile: HidHide is in. After RebootRequired
            // GamepadPassthroughController still waits until the driver actually works.
            bool installed = result.Outcome is InstallOutcome.Success or InstallOutcome.RebootRequired;
            if (installed)
            {
                await RefreshDriverStatus().ConfigureAwait(true);
                SaveUseHidHide(true);
            }

            ct.ThrowIfCancellationRequested();
            if (!installed)
                toggle.Checked = false;
            showStatus(DescribeInstallOutcome(result.Outcome));
        }

        private static void SaveUseHidHide(bool enabled)
        {
            AppSettings.Instance.UseHidHide = enabled;
            RequestSave();
        }

        private static string DescribeInstallOutcome(InstallOutcome outcome) => outcome switch
        {
            InstallOutcome.Success => string.Empty,
            InstallOutcome.RebootRequired => "Restart your computer to finish setup.",
            InstallOutcome.ElevationDeclined => "Elevation was cancelled.",
            InstallOutcome.NetworkError => "No network - couldn't download the driver.",
            InstallOutcome.DiskError => "Couldn't save the driver - check disk space.",
            InstallOutcome.SignatureVerificationFailed => "Driver signature check failed.",
            InstallOutcome.InstallFailed => "Driver install failed - see log.",
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
        };

        private async Task ReconcileHidHideToggleAsync(ToggleSwitch toggle, Action<string> showStatus, CancellationToken ct)
        {
            var driverStatus = await DetectDriverStatus(ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || toggle.IsDisposed)
                return;

            bool enabled = DriverDependency.ShouldToggleBeEnabled(driverStatus);
            toggle.Enabled = enabled;
            showStatus(enabled ? string.Empty : HidHideNeedsDriversText);
            _driversCheck.MarkCompleted();
        }

        private void AddChipField(string label, Func<List<string>> getItems, Action<List<string>> onChanged)
        {
            if (_card == null) throw new InvalidOperationException("AddChipField called outside a card");

            var nameLabel = new Label
            {
                Text = label,
                AutoSize = true,
                Location = new Point(CardPadding, _cardY),
                Font = Theme.UiFontBold,
                ForeColor = Theme.Ink,
            };
            _card.Controls.Add(nameLabel);
            _cardY += 20;

            var chips = new ChipList
            {
                Location = new Point(CardPadding, _cardY),
                MaximumSize = new Size(_card.Width - CardPadding * 2, 0),
                TabIndex = _nextTabIndex++,
                AccessibleName = label,
            };
            chips.ApplyPalette(Theme.Bg, Theme.Line, Theme.Ink, Theme.Muted, Theme.Surface2, Theme.Accent);
            chips.SetItems(getItems());
            chips.ItemsChanged += items =>
            {
                onChanged(items);
                RequestSave();
            };
            _card.Controls.Add(chips);
            chips.PerformLayout();
            _onShown.Add(() =>
            {
                var items = getItems();
                if (!chips.GetItems().SequenceEqual(items, StringComparer.Ordinal))
                    chips.SetItems(items);
            });

            _cardY += Math.Max(chips.Height, 32) + 10;
        }

        // ============ saving ============

        private static void RequestSave() => AppSettings.Instance.RequestSave();

        // Closing only hides this window, so showing and hiding start and stop its background work.
        protected override void OnVisibleChanged(EventArgs e)
        {
            _statusTimer.Enabled = Visible;
            if (Visible)
            {
                RefreshStatus();
                foreach (var refresh in _onShown)
                    refresh();
            }
            // Skipped during teardown, which has already disposed the runner.
            else if (!Disposing && !IsDisposed)
            {
                StopBackgroundWork();
            }
            base.OnVisibleChanged(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            StopBackgroundWork();
            base.OnFormClosed(e);
        }

        // Cancelled rather than left running, so nothing touches controls while hidden; the runner
        // renews its token for the next show.
        private void StopBackgroundWork()
        {
            _operations.CancelAll();
            AppSettings.Instance.FlushPendingSave();
        }

        // ============ window dragging ============

        // Cards and the titlebar/status panels now cover most of the client area, so relying on
        // the form's own MouseDown (which only fires on exposed form background, never on a child
        // control sitting on top of it) left almost nowhere left to grab. Wiring this to specific
        // surfaces instead, using screen coordinates throughout, works regardless of which control
        // the drag started on.
        private bool _dragging;
        private Point _dragMouseStart;
        private Point _dragFormStart;

        private void EnableDragging(Control surface)
        {
            surface.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                _dragging = true;
                _dragMouseStart = Cursor.Position;
                _dragFormStart = Location;
            };
            surface.MouseMove += (_, __) =>
            {
                if (!_dragging) return;
                var cursor = Cursor.Position;
                Location = new Point(
                    _dragFormStart.X + (cursor.X - _dragMouseStart.X),
                    _dragFormStart.Y + (cursor.Y - _dragMouseStart.Y));
            };
            surface.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                    _dragging = false;
            };
        }
    }
}
