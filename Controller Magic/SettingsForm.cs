namespace ControllerMagic
{
    internal sealed partial class SettingsForm : Form
    {
        // Keeps one slider's controls in sync with AppSettings.
        private sealed class SliderSetting
        {
            public required SliderDefinition Definition { get; init; }
            public required Slider Slider { get; init; }
            public required Label Readout { get; init; }
            public CurvePreview? Curve { get; init; }
            public RadialGauge? Gauge { get; init; }

            // What the slider last showed, so reshowing the window redraws only a changed value.
            private int? _shown;

            public void RefreshFromSettings()
            {
                int value = Definition.Range.Clamp(Definition.Get(AppSettings.Instance));
                if (value == _shown)
                    return;
                Slider.Value = value;
                Readout.Text = Definition.FormatReadout(value);
                UpdateViz();
                _shown = value;
            }

            public void Commit()
            {
                Definition.Set(AppSettings.Instance, Slider.Value);
                RequestSave();
                Readout.Text = Definition.FormatReadout(Slider.Value);
                UpdateViz();
                _shown = Slider.Value;
            }

            private void UpdateViz()
            {
                int v = Slider.Value;
                if (Curve != null && Definition.Curve is { } curve)
                {
                    Curve.CurveFn = t => curve(v, t);
                    Curve.Redraw();
                }
                if (Gauge != null && Definition.Gauge is { } fraction)
                    Gauge.Fraction = fraction(v);
            }
        }

        // Layout sizes are in 96 DPI pixels; Px scales them for the screen the window is on.
        private const int WindowWidth = 684;
        private const int TitleBarHeight = 40;
        private const int StatusRowHeight = 34;
        private const int ToggleWidth = 40;
        private const int ToggleHeight = 22;
        private const int OuterMargin = 16;
        private const int CardPadding = 14;
        private const int VizWidth = 64;
        private const int VizHeight = 34;
        private const int VizGap = 10;
        private const int ToggleRowGap = 10;
        private const int ListNameHeight = 20;
        private const int ListGap = 10;
        private const int MinListHeight = 32;

        // Row height is the preview's, so every slider row is one line of the same height.
        private const int SliderRowStep = VizHeight + 4;

        private sealed record SliderRow(CardPanel Card, int Y, Label Name, Slider Slider, Label Readout, Control? Viz, string WidestReadout);

        private readonly List<SliderRow> _sliderRows = [];

        // Top is where the card's first list starts; the ones below follow from the heights above them.
        private sealed record ListField(int Top, Label Name, ChipList Chips);

        private readonly List<ListField> _listFields = [];

        private readonly ControllerPoller _poller;
        private readonly System.Windows.Forms.Timer _statusTimer;
        private readonly ToolTip _toolTip = new();
        private readonly UiOperationRunner _operations = new(AppLog.Default);

        // Each control's refresh for when the kept-alive window is shown again.
        private readonly List<Action> _onShown = [];

        // Every page is built once and kept; selecting one only toggles which card is visible.
        private readonly Dictionary<SettingsPage, CardPanel> _pages = [];
        private readonly SettingsPage[] _pageOrder = Enum.GetValues<SettingsPage>();

        private int _dpi = Dpi.Default;
        private bool _wasMinimized;

        // Gives each control its font, size and position at the window's DPI; run in the order added.
        private readonly List<Action> _placements = [];

        private int _nextTabIndex;
        private CardPanel? _card;
        private SettingsPage _cardPage;
        private int _cardY;

        private NavList? _nav;
        private Panel? _pageHost;
        private SettingsPage _shownPage;

        internal SettingsPage ShownPage => _shownPage;

        private Panel? _statusDot;
        private Color _statusColor = Palette.Muted;
        private Label? _statusLabel;
        private Label? _reconnectIcon;
        private ToggleSwitch? _hidHideToggle;

        private const string WarningGlyph = "\uE7BA";
        private const string ReconnectHint = "Turn your controller off and on to finish hiding it. With several connected, do this for each.";

        // The system changes the window asks for, replaceable so tests never reach UAC, schtasks or the drivers.
        internal Func<CancellationToken, Task<bool>> IsStartupEnabled { get; set; }
        internal Func<bool, Task<bool>> SetStartupEnabled { get; set; }
        internal Func<CancellationToken, Task<DriverStatus>> DetectDriverStatus { get; set; }
        internal Func<DriverStatus, IProgress<string>?, CancellationToken, Task<InstallResult>> InstallDrivers { get; set; }
        internal Func<Task> RefreshDriverStatus { get; set; }

        // The usable part of the window's screen, replaceable so tests can have a short one.
        internal Func<Rectangle> WorkArea { get; set; }

        // Each re-show within this skips spawning schtasks and probing the drivers again.
        private static readonly TimeSpan SystemCheckFreshFor = TimeSpan.FromMinutes(1);
        private readonly RecentCheck _startupCheck = new(TimeProvider.System, SystemCheckFreshFor);
        private readonly RecentCheck _driversCheck = new(TimeProvider.System, SystemCheckFreshFor);

        internal SettingsForm(ControllerPoller poller)
        {
            _poller = poller;
            IsStartupEnabled = StartupHelper.IsEnabledAsync;
            SetStartupEnabled = enabled => StartupHelper.SetEnabledAsync(enabled);
            DetectDriverStatus = _poller.DetectDriverStatusAsync;
            InstallDrivers = DriverInstaller.InstallAsync;
            RefreshDriverStatus = _poller.RefreshDriverStatusAsync;
            // Until it is shown, the window is headed for the cursor's screen.
            WorkArea = () => (Visible ? Screen.FromControl(this) : Screen.FromPoint(Cursor.Position)).WorkingArea;

            InitializeComponent();
            Icon = Theme.AppIcon;

            _statusTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _statusTimer.Tick += (_, __) => RefreshStatus();

            BuildLayout();
            ScaleTo(Dpi.OfMonitorAt(Cursor.Position));
        }

        private int Px(int pixels) => Dpi.Scale(pixels, _dpi);

        private int HeaderHeight => Px(TitleBarHeight) + Px(StatusRowHeight);

        private void ScaleTo(int dpi)
        {
            _dpi = dpi;
            // Positions are those of an unscrolled page.
            if (_pageHost != null)
            {
                _pageHost.AutoScrollPosition = Point.Empty;
                _pageHost.AutoScroll = false;
            }

            Font = Theme.At(DefaultFont, dpi);
            ClientSize = new Size(Px(WindowWidth), ClientSize.Height);
            foreach (var place in _placements)
                place();
            FitBody();
            Invalidate(true);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            ArgumentNullException.ThrowIfNull(e);

            // The window places its own controls; WinForms' scaling would stretch what that placed.
            e.Cancel = true;
            base.OnDpiChanged(e);
            Location = e.SuggestedRectangle.Location;
            ScaleTo(e.DeviceDpiNew);
            // A drag carries on from where the window was put.
            if (_dragging)
            {
                _dragMouseStart = Cursor.Position;
                _dragFormStart = Location;
            }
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

            AddSliderPage(SettingsPage.Mouse);
            AddSliderPage(SettingsPage.Deadzones);
            AddSliderPage(SettingsPage.Controller);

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

            // Once every row has its fonts.
            _placements.Add(LayoutSliderRows);
            ShowInitialPage();

            // Tab order: navigation, then the page, then Close last.
            titleBar.TabIndex = Controls.Count;

            RefreshStatus();
        }

        // ============ chrome ============

        private void PaintBottomLine(Control row, Graphics graphics)
        {
            using var line = new SolidBrush(Palette.Line);
            graphics.FillRectangle(line, 0, row.Height - Px(1), row.Width, Px(1));
        }

        private Panel BuildTitleBar()
        {
            var bar = new Panel { BackColor = Palette.TitlebarBg };
            bar.Paint += (_, e) => PaintBottomLine(bar, e.Graphics);

            var glyph = new Label
            {
                Text = "\U0001F3AE",
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
            };
            var name = new Label
            {
                Text = "Controller Magic",
                AutoSize = true,
                ForeColor = Palette.Ink,
            };
            var close = new GlyphButton
            {
                Text = "✕",
                ForeColor = Palette.Muted,
                HoverColor = Palette.Ink,
                FocusColor = Palette.Accent,
                AccessibleName = "Close",
            };
            _placements.Add(() =>
            {
                bar.Bounds = new Rectangle(0, 0, ClientSize.Width, Px(TitleBarHeight));
                glyph.Font = Theme.At(Theme.EmojiFont, _dpi);
                glyph.Bounds = new Rectangle(Px(14), Px(8), Px(24), Px(24));
                name.Font = Theme.At(Theme.UiFontBold, _dpi);
                name.Location = new Point(Px(44), Px(12));
                close.Font = Theme.At(Theme.GlyphFont, _dpi);
                close.Bounds = new Rectangle(ClientSize.Width - Px(38), Px(6), Px(28), Px(28));
            });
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
            return bar;
        }

        private void BuildStatusRow()
        {
            var row = new Panel { BackColor = Palette.Surface };
            row.Paint += (_, e) => PaintBottomLine(row, e.Graphics);

            _statusDot = new Panel();
            _statusDot.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var b = new SolidBrush(_statusColor);
                e.Graphics.FillEllipse(b, 0, 0, _statusDot.Width, _statusDot.Height);
            };

            _statusLabel = new Label
            {
                Text = "Checking…",
                AutoSize = true,
                ForeColor = Palette.Muted,
            };

            row.Controls.Add(_statusDot);
            row.Controls.Add(_statusLabel);
            Controls.Add(row);

            var (dot, label) = (_statusDot, _statusLabel);
            _placements.Add(() =>
            {
                row.Bounds = new Rectangle(0, Px(TitleBarHeight), ClientSize.Width, Px(StatusRowHeight));
                dot.Bounds = new Rectangle(Px(16), Px(13), Px(8), Px(8));
                label.Font = Theme.At(Theme.UiFontBold, _dpi);
                label.Location = new Point(Px(31), Px(9));
            });

            EnableDragging(row);
        }

        internal void RefreshStatus()
        {
            if (_statusLabel == null || _statusDot == null) return;

            bool connected = _poller.IsControllerConnected;
            Color dotColor = connected ? Palette.Good : Palette.Muted;
            // Repainted only on a change, as this ticks every 500 ms.
            if (_statusColor != dotColor)
            {
                _statusColor = dotColor;
                _statusDot.Invalidate();
            }
            _statusLabel.Text = _poller.ControllerStatusText;
            _statusLabel.ForeColor = connected ? Palette.Ink : Palette.Muted;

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
                BackColor = Palette.Bg,
                AccessibleName = "Settings page",
            };
            EnableDragging(_pageHost);

            _nav = new NavList
            {
                TabIndex = 0,
                AccessibleName = "Settings pages",
            };
            _nav.SetItems([.. _pageOrder.Select(page => new NavList.Item(SettingsPages.Title(page), SettingsPages.Glyph(page)))]);
            _nav.SelectedIndex = Array.IndexOf(_pageOrder, AppSettings.Instance.LastSettingsPage);

            Controls.Add(_nav);
            Controls.Add(_pageHost);

            var (nav, host) = (_nav, _pageHost);
            _placements.Add(() =>
            {
                nav.LayoutDpi = _dpi;
                nav.Location = new Point(0, HeaderHeight);
                nav.Width = Px(Theme.NavWidth);
                host.Location = new Point(Px(Theme.NavWidth), HeaderHeight);
                host.Width = ClientSize.Width - Px(Theme.NavWidth);
            });
        }

        private int TallestPage => _pages.Values.Max(card => card.Height) + Px(OuterMargin) * 2;

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            bool minimized = WindowState == FormWindowState.Minimized;
            bool restored = _wasMinimized && !minimized;
            _wasMinimized = minimized;
            if (restored)
                ScaleTo(_dpi);
        }

        // Window height is the tallest page, so none scrolls; a screen too short for that scrolls the page area instead.
        internal void FitBody()
        {
            if (_nav == null || _pageHost == null || WindowState == FormWindowState.Minimized) return;

            // Derived from the window style rather than Height - ClientSize.Height, which goes negative
            // whenever Windows caps the outer height (e.g. SM_CYMAXTRACK) below the requested client height.
            int chrome = HeaderHeight + SizeFromClientSize(Size.Empty).Height;
            var area = WorkArea();
            int height = SettingsWindowFit.BodyHeight(Math.Max(TallestPage, NavList.ContentHeight(_pageOrder.Length, _dpi)), chrome, area.Height);

            ClientSize = new Size(Px(WindowWidth), HeaderHeight + height);
            _nav.Height = height;
            _pageHost.Height = height;
            // A window that has grown since it was last shown must not end below the screen.
            Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
            UpdateScrolling();
        }

        private void UpdateScrolling()
        {
            if (_pageHost == null) return;

            bool scrolls = TallestPage > _pageHost.Height;
            if (scrolls)
            {
                // Pages are laid out to the full width, so keep the scrollbar from also adding a horizontal one.
                _pageHost.HorizontalScroll.Enabled = false;
                _pageHost.HorizontalScroll.Visible = false;
            }
            else
            {
                _pageHost.AutoScrollPosition = Point.Empty;
            }
            _pageHost.AutoScroll = scrolls;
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

            // Scrolled back first: a card that gets its handle while the area is scrolled is moved again by the reset.
            _pageHost.AutoScrollPosition = Point.Empty;
            _pages[page].Visible = true;
            _pages[_shownPage].Visible = false;
            _shownPage = page;

            AppSettings.Instance.LastSettingsPage = page;
            RequestSave();
        }

        // ============ cards ============

        private void BeginCard(SettingsPage page)
        {
            string title = SettingsPages.Title(page);
            var card = new CardPanel { AccessibleName = title };
            _card = card;
            _cardPage = page;
            _cardY = CardPadding;

            var head = new Label
            {
                Text = title.ToUpperInvariant(),
                AutoSize = true,
                ForeColor = Palette.Muted,
            };
            card.Controls.Add(head);
            int y = _cardY;
            _placements.Add(() =>
            {
                card.CornerRadius = 8f * Dpi.Factor(_dpi);
                card.Location = new Point(Px(OuterMargin), Px(OuterMargin));
                card.Width = ClientSize.Width - Px(Theme.NavWidth) - Px(OuterMargin) * 2;
                head.Font = Theme.At(Theme.CaptionFont, _dpi);
                head.Location = new Point(Px(CardPadding), Px(y));
            });
            _cardY += 22;
        }

        private void EndCard()
        {
            if (_card == null || _pageHost == null) return;
            var card = _card;
            // Lists size their card from what is in them.
            if (_listFields.Any(field => field.Chips.Parent == card))
            {
                _placements.Add(() => PlaceLists(card));
            }
            else
            {
                int height = _cardY + CardPadding - 4;
                _placements.Add(() => card.Height = Px(height));
            }

            _pageHost.Controls.Add(card);
            _pages.Add(_cardPage, card);
            _card = null;
        }

        // ============ controls ============

        private void AddSliderPage(SettingsPage page)
        {
            BeginCard(page);
            foreach (var definition in SliderDefinition.On(page))
                AddSlider(definition);
            EndCard();
        }

        private void AddSlider(SliderDefinition definition)
        {
            if (_card == null) throw new InvalidOperationException("AddSlider called outside a card");

            var nameLabel = new Label
            {
                Text = definition.Name,
                AutoSize = true,
                ForeColor = Palette.Ink,
            };
            _card.Controls.Add(nameLabel);

            var readout = new Label
            {
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Palette.Accent,
            };
            _card.Controls.Add(readout);

            var slider = new Slider
            {
                Minimum = definition.Range.Min,
                Maximum = definition.Range.Max,
                TabIndex = _nextTabIndex++,
                AccessibleName = definition.Name,
            };
            _card.Controls.Add(slider);

            CurvePreview? curve = null;
            RadialGauge? gauge = null;
            if (definition.Curve != null)
            {
                curve = new CurvePreview();
                _card.Controls.Add(curve);
            }
            else if (definition.Gauge != null)
            {
                gauge = new RadialGauge();
                _card.Controls.Add(gauge);
            }

            var viz = (Control?)curve ?? gauge;
            string widestReadout = WiderText(
                definition.FormatReadout(definition.Range.Min), definition.FormatReadout(definition.Range.Max), Theme.MonoFont);
            _sliderRows.Add(new SliderRow(_card, _cardY, nameLabel, slider, readout, viz, widestReadout));
            _cardY += SliderRowStep;
            _placements.Add(() =>
            {
                nameLabel.Font = Theme.At(Theme.UiFontBold, _dpi);
                readout.Font = Theme.At(Theme.MonoFont, _dpi);
                if (viz != null)
                    viz.Size = new Size(Px(VizWidth), Px(VizHeight));
            });

            var setting = new SliderSetting
            {
                Definition = definition,
                Slider = slider,
                Readout = readout,
                Curve = curve,
                Gauge = gauge,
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
                    Px(CardPadding), row.Card.Width - Px(CardPadding) * 2, labelWidth, readoutWidth, Px(VizWidth), Px(VizGap));
                row.Name.Location = new Point(columns.LabelX, CentredIn(row.Y, row.Name.PreferredHeight));
                row.Slider.Bounds = new Rectangle(columns.SliderX, CentredIn(row.Y, Px(20)), columns.SliderWidth, Px(20));
                row.Readout.Bounds = new Rectangle(columns.ReadoutX, CentredIn(row.Y, Px(16)), columns.ReadoutWidth, Px(16));
                row.Viz?.Location = new Point(columns.VizX, Px(row.Y));
            }
        }

        // Where something that high goes to sit in the middle of the row starting at rowY.
        private int CentredIn(int rowY, int height) => Px(rowY) + (Px(VizHeight) - height) / 2;

        // A row with its name on the left and its switch on the right.
        private void PlaceToggleRow(Control card, Label name, ToggleSwitch toggle, int y)
        {
            name.Font = Theme.At(Theme.UiFontBold, _dpi);
            name.Location = new Point(Px(CardPadding), Px(y + 3));
            toggle.Bounds = new Rectangle(card.Width - Px(CardPadding) - Px(ToggleWidth), Px(y), Px(ToggleWidth), Px(ToggleHeight));
        }

        private void AddStartupToggle()
        {
            if (_card == null) throw new InvalidOperationException("AddStartupToggle called outside a card");

            var title = new Label
            {
                Text = "Start with Windows",
                AutoSize = true,
                ForeColor = Palette.Ink,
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

            var (card, y) = (_card, _cardY);
            _placements.Add(() => PlaceToggleRow(card, title, toggle, y));
            _cardY += ToggleHeight;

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
                ForeColor = Palette.Ink,
            };

            var toggle = new ToggleSwitch
            {
                Checked = get(),
                TabIndex = _nextTabIndex++,
                AccessibleName = name,
            };
            toggle.Toggled += (_, __) =>
            {
                set(toggle.Checked);
                RequestSave();
            };

            _card.Controls.Add(title);
            _card.Controls.Add(toggle);
            var (card, y) = (_card, _cardY);
            _placements.Add(() => PlaceToggleRow(card, title, toggle, y));
            _cardY += ToggleHeight;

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
        private async Task ReconcileStartupToggleAsync(
            ToggleSwitch toggle, Func<bool> userChanged, RecentCheck check, CancellationToken ct)
        {
            bool actuallyEnabled = await IsStartupEnabled(ct).ConfigureAwait(true);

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
                ForeColor = Palette.Ink,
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

            // Beside the name while the controller still needs a reconnect to be fully hidden.
            var reconnectIcon = new Label
            {
                Text = WarningGlyph,
                AutoSize = true,
                ForeColor = Palette.Accent,
                Visible = false,
                AccessibleName = ReconnectHint,
            };
            _toolTip.SetToolTip(reconnectIcon, ReconnectHint);
            _reconnectIcon = reconnectIcon;
            _hidHideToggle = toggle;

            // Status shares the toggle's row, bounded to the gap between name (and icon) and switch; a long
            // one is cut with an ellipsis and shown whole in a tooltip rather than running under the switch.
            var status = new Label
            {
                Text = "Checking...",
                AutoSize = false,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Palette.Muted,
            };
            _card.Controls.Add(title);
            _card.Controls.Add(reconnectIcon);
            _card.Controls.Add(status);
            _card.Controls.Add(toggle);
            var (card, y) = (_card, _cardY);
            _placements.Add(() =>
            {
                PlaceToggleRow(card, title, toggle, y);
                reconnectIcon.Font = Theme.At(Theme.IconFont, _dpi);
                reconnectIcon.Location = new Point(Px(CardPadding) + title.PreferredWidth + Px(4), Px(y + 4));
                int statusX = reconnectIcon.Left + reconnectIcon.PreferredWidth + Px(VizGap);
                status.Font = Theme.At(Theme.CaptionFont, _dpi);
                status.Bounds = new Rectangle(statusX, Px(y), Math.Max(0, toggle.Left - Px(VizGap) - statusX), Px(ToggleHeight));
            });
            _cardY += ToggleHeight + 2;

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
            var card = _card;

            var nameLabel = new Label
            {
                Text = label,
                AutoSize = true,
                ForeColor = Palette.Ink,
            };
            _card.Controls.Add(nameLabel);

            var chips = new ChipList
            {
                TabIndex = _nextTabIndex++,
                AccessibleName = label,
            };
            chips.ApplyPalette(Palette.Bg, Palette.Line, Palette.Ink, Palette.Muted, Palette.Surface2, Palette.Accent);
            chips.SetItems(getItems());
            chips.ItemsChanged += items =>
            {
                onChanged(items);
                RequestSave();
            };
            _card.Controls.Add(chips);
            _onShown.Add(() =>
            {
                var items = getItems();
                if (!chips.GetItems().SequenceEqual(items, StringComparer.Ordinal))
                    chips.SetItems(items);
            });

            _listFields.Add(new ListField(_cardY, nameLabel, chips));
            _placements.Add(() =>
            {
                nameLabel.Font = Theme.At(Theme.UiFontBold, _dpi);
                nameLabel.Left = Px(CardPadding);
                chips.LayoutDpi = _dpi;
                chips.Left = Px(CardPadding);
                chips.MaximumSize = new Size(card.Width - Px(CardPadding) * 2, 0);
                chips.PerformLayout();
            });
            chips.SizeChanged += (_, _) => OnListResized(card, chips);
        }

        private void PlaceLists(CardPanel card)
        {
            var fields = _listFields.Where(field => field.Chips.Parent == card).ToList();
            int y = Px(fields[0].Top);
            foreach (var field in fields)
            {
                field.Name.Top = y;
                field.Chips.Top = y + Px(ListNameHeight);
                y = field.Chips.Top + Math.Max(field.Chips.Height, Px(MinListHeight)) + Px(ListGap);
            }

            card.Height = y + Px(CardPadding - 4);
        }

        // A list that grows or shrinks moves what is below it, and the page scrolls if it no longer fits.
        private void OnListResized(CardPanel card, ChipList chips)
        {
            PlaceLists(card);
            UpdateScrolling();
            // The box being typed in must not move out of sight.
            if (chips.Controls.Cast<Control>().FirstOrDefault(control => control.Focused) is { } focused)
                _pageHost?.ScrollControlIntoView(focused);
        }

        // ============ saving ============

        private static void RequestSave() => AppSettings.Instance.RequestSave();

        // Closing only hides this window, so showing and hiding start and stop its background work.
        protected override void OnVisibleChanged(EventArgs e)
        {
            _statusTimer.Enabled = Visible;
            if (Visible)
            {
                if (DeviceDpi != _dpi)
                    ScaleTo(DeviceDpi);
                RefreshStatus();
                foreach (var refresh in _onShown)
                    refresh();
                // Lists may have changed height since the window was last fitted.
                FitBody();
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
