namespace ControllerMagic
{
    internal readonly record struct WheelSelection(int Sector, int Ring);

    internal sealed class ControllerPoller : IDisposable
    {
        private Thread? _thread;
        private volatile bool _running;

        // Hides the real pad from everything but this app while AppSettings.Instance.UseHidHide is
        // on and HidHide is installed, and hands it back to a fullscreen game.
        private readonly GamepadPassthroughController _passthrough;

        private readonly InputEmulator _input;
        private readonly FullscreenWatcher _fullscreen;
        private readonly IdlePowerOff _idlePowerOff;
        private readonly TaskbarClickFollower _taskbarFollower;
        private readonly SoundOutputCycler _soundOutputs;
        private readonly VolumeStepper _volume;
        private readonly Func<IPadReader> _createPadReader;
        private readonly Func<IPollPacer> _createPacer;

        public ControllerPoller(PollerPlatform platform)
        {
            _passthrough = platform.Passthrough;
            _input = new InputEmulator(platform.Input);
            _fullscreen = new FullscreenWatcher(TimeProvider.System, platform.Foreground);
            _idlePowerOff = new IdlePowerOff(TimeProvider.System, platform.PowerOff);
            _taskbarFollower = new TaskbarClickFollower(TimeProvider.System, platform.Windows);
            _soundOutputs = new SoundOutputCycler(platform.SoundOutputs);
            _volume = new VolumeStepper(platform.Volume);
            _createPadReader = platform.CreatePadReader;
            _createPacer = platform.CreatePacer;
        }

        // Raised on a background thread with the output now in use, or null when switching failed.
        public event Action<SoundOutput?>? SoundOutputChanged;

        // Raised on a background thread with the new level, or null when changing it failed; in step
        // order, so a handler must not block.
        public event Action<VolumeLevel?>? VolumeChanged;

        private const int SlowScrollIntervalMs = 200;
        private const int FastScrollIntervalMs = 20;

        private long _lastScrollTick;
        private long _lastHorizontalScrollTick;

        // Written on the poll thread, read from the UI thread (KeyboardOverlayForm's paint timer).
        // Same cross-thread-visibility reasoning as IsControllerConnected below, so volatile here too.
        private volatile bool _keyboardMode;
        private volatile int _keyboardLayer;
        private volatile int _currentSector;

        private bool _ltWasDown;
        private bool _rtWasDown;

        // Holding L2 + D-pad Up/Down keeps stepping the volume, as a held keyboard volume key does.
        private readonly HoldRepeat _volumeRepeat = new(TimeProvider.System, TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(100));
        private VolumeStep? _volumeHeld;

        private readonly TouchpadGate _touchpadGate = new(TimeProvider.System, TouchpadGate.DefaultQuietTime);

        // Set when the user pauses the app; the poll thread stands down on its next tick.
        public volatile bool Paused;

        public bool KeyboardMode => _keyboardMode;
        public int KeyboardLayer => _keyboardLayer;
        public int CurrentSector => _currentSector;

        // Written on the poll thread, read from the UI thread by Settings' status row. Plain
        // bool/string assignment is atomic in .NET, so this doesn't need a lock for a
        // best-effort status display.
        public volatile bool IsControllerConnected;
        public string ControllerStatusText { get; private set; } = "No controller detected";

        private static int StickDeadZone => AppSettings.Instance.StickDeadZone;
        private static int TouchpadSpeed => AppSettings.Instance.TouchpadSpeed;
        private static int ScrollDeadZone => AppSettings.Instance.ScrollDeadZone;
        private static float StickSensitivity => AppSettings.Instance.StickSensitivity;
        private static int KeyboardDeadZone => AppSettings.Instance.KeyboardDeadZone;
        private static float StickAccelPower => AppSettings.Instance.StickAccelPower;
        private static float StickRampSeconds => AppSettings.Instance.StickRampSeconds;

        private volatile int _slotIndex;
        public int SlotIndex => _slotIndex;

        private PadButtons _prevButtons;

        private PadButtons _lastRawButtons;
        private PadButtons _stableButtons;
        private readonly HeldButtonGate _heldOverButtons = new();

        // Longer than the passthrough's own shutdown wait, which runs inside the joined thread.
        private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(5);

        public void Start() => StartThread(Loop);

        internal void StartThread(ThreadStart body)
        {
            if (_running) return;

            _running = true;
            _thread = new Thread(body)
            {
                IsBackground = true,
                Name = "ControllerPoller"
            };
            _thread.Start();
        }

        public void Stop() => Stop(StopWait);

        // Bounded so Exit can't hang on a loop stuck in a native call; the uncloak its finally
        // would have run happens here instead (Shutdown is idempotent and thread-safe). A second
        // call returns at once, so session end and Exit don't each wait out the timeout.
        internal bool Stop(TimeSpan timeout)
        {
            _running = false;
            var thread = Interlocked.Exchange(ref _thread, null);
            if (thread is null || thread.Join(timeout))
                return true;

            AppLog.Default.Warning(
                $"ControllerPoller: poll thread still running {timeout.TotalSeconds:0.##}s after Stop; shutting down without it");
            _passthrough.Shutdown();
            return false;
        }

        // Loop()'s finally block already uncloaks via _passthrough.Shutdown() by the
        // time Stop() returns - this makes sure that has happened.
        public void Dispose() => _passthrough.Shutdown();

        // For Settings' "Use HidHide" toggle: whether it should currently be
        // enabled/checked, and a way to tell the poller a fresh install just succeeded.
        public Task<DriverStatus> DetectDriverStatusAsync(CancellationToken ct = default) =>
            _passthrough.DetectDriverStatusAsync(ct);

        public Task RefreshDriverStatusAsync() => Task.Run(_passthrough.RefreshDriverStatus);

        private void Loop()
        {
            _passthrough.AllowListBeforeDeviceScan();

            // Constructed and used only on this thread: SDL's event queue is meant to be pumped
            // consistently from a single thread for its whole lifetime.
            using var padReader = _createPadReader();
            using var pacer = _createPacer();

            try
            {
                while (_running)
                {
                    int sleepMs;
                    try
                    {
                        sleepMs = RunTick(padReader);
                    }
                    catch (Exception ex)
                    {
                        RecoverFromTickFault(ex);
                        sleepMs = PollIntervalMs;
                    }

                    pacer.Wait(sleepMs);
                }
            }
            finally
            {
                // Covers both the ordinary clean-exit path (Stop() joins this thread, so this runs
                // before Stop() returns) and a same-process crash on this thread - see
                // GamepadPassthroughController.Shutdown for why a crash/force-kill that skips this
                // entirely is still recovered from, on the next launch.
                _passthrough.Shutdown();
            }
        }

        private const int PollIntervalMs = 8;
        private const int FullscreenPollIntervalMs = 100;
        // With no controller there's nothing to be smooth for; a new one is still read within this.
        private const int NoPadPollIntervalMs = 250;
        // Only how soon Resume takes effect.
        private const int PausedPollIntervalMs = 250;
        // A pad nobody touches is read at about 60 Hz: a press must outlast one such tick plus one fast
        // one to pass the debounce, so a slower rest would miss quick taps.
        private const int RestingPollIntervalMs = 16;
        private const int RestAfterMs = 2000;

        private readonly AdaptivePollRate _pollRate = new(PollIntervalMs, RestingPollIntervalMs, RestAfterMs);

        // Whether the last full tick found a pad. While false, nothing needs the fullscreen check
        // or the taskbar follower, unless the passthrough has a pad to unhide for a game.
        private bool _padPresent;

        // Returns how long to wait before the next tick.
        private int RunTick(IPadReader padReader)
        {
            if (StandDownIfPaused() is { } pausedSleepMs)
            {
                padReader.ReleaseLightbar();
                return pausedSleepMs;
            }

            bool blockedFullscreen = (_padPresent || _passthrough.HidesPad) && _fullscreen.IsBlocked();
            _passthrough.SetFullscreenSuspended(blockedFullscreen);
            var mode = ControllerLights.ComputeMode(blockedFullscreen, _keyboardMode, padReader.Battery);
            if (ControllerLights.LightbarFor(mode) is { } lightbar)
                padReader.SetLightbar(lightbar);
            else
                padReader.ReleaseLightbar();

            if (blockedFullscreen)
            {
                // A game has the pad; its use isn't seen here, so it must never count as idle.
                _idlePowerOff.Reset();
                StandDownForFullscreen();
                return FullscreenPollIntervalMs;
            }

            padReader.PumpEvents();
            padReader.SetPlayerLights(ControllerLights.PlayerLightsOff);

            var thresholds = new IdleThresholds(StickDeadZone, ScrollDeadZone);
            bool gotPad = padReader.TryGetLatest(out var pad);

            IsControllerConnected = gotPad;
            _openPads = padReader.Connections;
            TrackConnection(padReader.ActiveConnection);

            if (gotPad)
                _idlePowerOff.Observe(pad, padReader.BluetoothAddress, thresholds, TimeSpan.FromMinutes(AppSettings.Instance.ControllerIdleOffMinutes));

            // A pad that arrives while a game is fullscreen must be left to the game from its first tick.
            if (gotPad && !_padPresent && _fullscreen.IsBlocked())
            {
                _padPresent = true;
                _idlePowerOff.Reset();
                StandDownForFullscreen();
                return FullscreenPollIntervalMs;
            }

            _padPresent = gotPad;
            bool padInUse = gotPad && IdlePowerOff.IsActive(pad, thresholds);

            // Input that resumes after a dropout must not replay held buttons as fresh presses.
            if (gotPad && !padReader.ReportsStopped)
            {
                pad.Buttons = FilterButtons(pad.Buttons);

                if (_keyboardMode)
                {
                    ProcessKeyboardMode(pad);
                }
                else
                {
                    ProcessSticks(pad);
                    ProcessTouchpad(pad);
                }

                ProcessButtons(pad);
            }
            else
            {
                HandlePadLost();
            }

            // An armed follower is still mid-launch, so it keeps watching after the pad is gone.
            if ((gotPad || _taskbarFollower.IsArmed) && AppSettings.Instance.TaskbarAppsFollowCursor)
                _taskbarFollower.Tick();

            TickPassthrough();
            return NextPollInterval(gotPad, padInUse);
        }

        private int NextPollInterval(bool gotPad, bool padInUse)
        {
            if (!gotPad)
            {
                _pollRate.Reset();
                return NoPadPollIntervalMs;
            }

            // A resting pad polls slowly too: the first input after a rest waits at most one
            // resting tick, then the rate is fast again.
            return _pollRate.Next(padInUse, Environment.TickCount64);
        }

        private readonly RepeatingFaultThrottle _tickFaults = new(TimeProvider.System);

        // A throwing tick (including a KeyboardModeChanged or notice subscriber, which run here)
        // must not end the thread. Held buttons are suppressed until released, since the failed
        // tick never recorded them and would otherwise fire their press again on every tick.
        private void RecoverFromTickFault(Exception ex)
        {
            if (_tickFaults.Record(ex) is { } report)
            {
                if (report.IsNew)
                    AppLog.Default.Error("ControllerPoller: a poll tick failed; releasing held input and carrying on", ex);
                else
                    AppLog.Default.Error($"ControllerPoller: the same poll tick failure repeated {report.Repeats} more times");
            }

            try
            {
                ReleaseHeldInput();
                _heldOverButtons.SuppressHeld();
            }
            catch (Exception releaseEx)
            {
                AppLog.Default.Warning("ControllerPoller: failed to release held input after a tick failure", releaseEx);
            }
        }

        // The game gets the pad to itself: passthrough stands down through its normal tick, and
        // nothing this app pressed stays held while it isn't reading the pad.
        internal void StandDownForFullscreen()
        {
            PauseInput();

            _passthrough.SetFullscreenSuspended(true);
            TickPassthrough();
        }

        private void TickPassthrough() => _passthrough.Tick(_openPads);

        // Null while running; when paused, the wait before the next tick, with everything stood down.
        internal int? StandDownIfPaused()
        {
            if (!Paused)
                return null;

            StandDownForPause();
            return PausedPollIntervalMs;
        }

        // Pause: the pad behaves as if this app weren't running until it is resumed.
        internal void StandDownForPause()
        {
            if (_keyboardMode)
            {
                SetKeyboardMode(false);
            }

            _idlePowerOff.Reset();
            // Resuming must re-check for a fullscreen game before driving a pad found again.
            _padPresent = false;
            IsControllerConnected = false;
            ControllerStatusText = "Paused";
            _statusTextStale = true;
            StandDownForFullscreen();
        }

        internal void HandlePadLost() => PauseInput();

        private void OnControllerClick()
        {
            if (AppSettings.Instance.TaskbarAppsFollowCursor)
                _taskbarFollower.OnControllerClick();
        }

        // Whatever was held or moving when input stopped must not resume as a press, a click or a
        // stick already at full ramp speed; triggers count as held until released.
        private void PauseInput()
        {
            ReleaseHeldInput();
            _heldOverButtons.SuppressHeld();
            _lastRawButtons = PadButtons.None;
            _stableButtons = PadButtons.None;
            _prevButtons = PadButtons.None;
            _ltWasDown = true;
            _rtWasDown = true;
            _volumeHeld = null;
            _volumeRepeat.Reset();
            _moveHoldStartTick = 0;
            _dxRemainder = 0;
            _dyRemainder = 0;
        }

        internal PadButtons FilterButtons(PadButtons raw) => DebounceButtons(_heldOverButtons.Filter(raw));

        private void ReleaseHeldInput()
        {
            _touchpadMouse.Reset();
            _touchpadHoldsLeft = false;
            _input.SetLeftButtonState(false);
        }

        private IReadOnlyList<PadConnection> _openPads = [];
        private PadConnection? _connection;
        private bool _statusTextStale;

        // Runs every tick, but does its work (and allocates) only when a pad connects, leaves or
        // takes over, or after a pause.
        internal void TrackConnection(PadConnection? connection)
        {
            if (connection != _connection)
            {
                _connection = connection;
                _statusTextStale = true;
                // An idle wait belongs to one pad, never to the one that takes over from it.
                _idlePowerOff.Reset();
                // Lets a log show which pad took over when input stops.
                AppLog.Default.Info($"ControllerPoller: input source {Describe(connection)}");
            }

            if (!_statusTextStale)
                return;

            _statusTextStale = false;
            ControllerStatusText = connection is null ? "No controller detected" : $"Connected: {connection.Name}";
        }

        private static string Describe(PadConnection? connection) => connection switch
        {
            null => "no pad",
            { Identity: { } id } => $"{connection.Name} {id.VendorId:X4}:{id.ProductId:X4}",
            _ => $"{connection.Name} (no device identity)",
        };

        // Some pads (PS4/PS5 over Bluetooth especially, or when routed through a virtual XInput
        // layer like Steam's controller support) can report a single-tick flicker on the D-pad or
        // face buttons - a spurious blip that WasPressed() would otherwise read as a real press
        // and fire on. Requiring two consecutive identical polls before trusting a reading filters
        // that out while staying well under human reaction time (this loop runs at ~125Hz).
        internal PadButtons DebounceButtons(PadButtons raw)
        {
            if (raw == _lastRawButtons)
                _stableButtons = raw;
            _lastRawButtons = raw;
            return _stableButtons;
        }

        // Sub-pixel remainder carried between ticks so slow movement (< 1px/tick) accumulates into
        // whole pixels smoothly instead of being truncated away every frame (which reads as
        // stair-stepped, laggy motion at low stick deflection).
        private double _dxRemainder;
        private double _dyRemainder;

        // Tick the stick was last pushed past the deadzone after being centered; 0 while centered.
        // Drives the hold-time speed ramp below.
        private long _moveHoldStartTick;

        private void ProcessSticks(PadState pad)
        {
            var lx = pad.LeftThumbX;
            var ly = pad.LeftThumbY;
            var mag = StickMath.Magnitude(lx, ly);
            if (StickMath.IsInsideDeadZone(mag, StickDeadZone))
            {
                _dxRemainder = 0;
                _dyRemainder = 0;
                _moveHoldStartTick = 0;
                HandleScroll(pad.RightThumbY, pad.RightThumbX);
                return;
            }

            long now = Environment.TickCount64;
            if (_moveHoldStartTick == 0)
                _moveHoldStartTick = now;
            double heldSeconds = (now - _moveHoldStartTick) / 1000.0;

            var normX = lx / 32767.0;
            var normY = ly / 32767.0;

            var normMag = mag / 32767.0;
            if (normMag > 1.0) normMag = 1.0;

            var curvedMag = Math.Pow(normMag, StickAccelPower);
            var holdRamp = ComputeHoldRamp(heldSeconds, StickRampSeconds);

            var factor = curvedMag * holdRamp * StickSensitivity * 1000.0;

            double exactDx = normX * factor + _dxRemainder;
            double exactDy = -normY * factor + _dyRemainder;

            var dx = (int)exactDx;
            var dy = (int)exactDy;

            _dxRemainder = exactDx - dx;
            _dyRemainder = exactDy - dy;

            if (dx != 0 || dy != 0)
                _input.MoveMouse(dx, dy);

            HandleScroll(pad.RightThumbY, pad.RightThumbX);
        }

        private readonly TouchpadMouse _touchpadMouse = new(TimeProvider.System);
        private bool _touchpadHoldsLeft;

        internal void ProcessTouchpad(PadState pad)
        {
            bool otherInput = IdlePowerOff.IsActiveBesidesTouchpad(pad, new IdleThresholds(StickDeadZone, ScrollDeadZone));
            if (!_touchpadGate.Allows(pad.AnyTouchActive, otherInput))
            {
                // Forgotten, not ended: ending a blocked touch could read it as a tap.
                _touchpadMouse.Reset();
                _touchpadHoldsLeft = false;
                return;
            }

            var touch = _touchpadMouse.Update(
                pad.FirstFinger, pad.SecondFinger, (pad.Buttons & PadButtons.TouchpadClick) != 0, TouchpadSpeed);
            _touchpadHoldsLeft = touch.HoldLeft;

            if (touch.Dx != 0 || touch.Dy != 0)
                _input.MoveMouse(touch.Dx, touch.Dy);

            if (touch.ScrollY != 0)
                _input.MouseWheelVertical(touch.ScrollY);

            if (touch.ScrollX != 0)
                _input.MouseWheelHorizontal(touch.ScrollX);

            switch (touch.Click)
            {
                case TouchClick.Left:
                    _input.LeftClick();
                    OnControllerClick();
                    break;
                case TouchClick.Right:
                    _input.RightClick();
                    break;
                case TouchClick.None:
                    break;
            }
        }

        // Logistic (S-curve) ramp: near 0 right after the stick leaves the deadzone, crosses the
        // midpoint at rampSeconds/2, and is near 1 by rampSeconds - a quick tap stays slow and
        // precise, while a sustained push reaches full speed quickly rather than snapping there
        // instantly. rampSeconds <= 0 disables the ramp (always full speed, prior behavior).
        internal static double ComputeHoldRamp(double heldSeconds, double rampSeconds)
        {
            if (rampSeconds <= 0.01)
                return 1.0;

            double midpoint = rampSeconds / 2.0;
            double steepness = Math.Log(19.0) / midpoint; // spans ~5% -> ~95% across [0, rampSeconds]
            return 1.0 / (1.0 + Math.Exp(-steepness * (heldSeconds - midpoint)));
        }

        private const int WheelNotch = 120; // in InputEvent.Delta's unit

        private void HandleScroll(short ry, short rx)
        {
            long now = Environment.TickCount64;
            int vertical = TryScroll(ry, ScrollDeadZone, now, ref _lastScrollTick);
            if (vertical != 0)
                _input.MouseWheelVertical(vertical);

            int horizontal = TryScroll(rx, ScrollDeadZone, now, ref _lastHorizontalScrollTick);
            if (horizontal != 0)
                _input.MouseWheelHorizontal(horizontal);
        }

        // Returns the wheel delta to send now, or 0.
        internal static int TryScroll(int axisValue, int deadZone, long now, ref long lastTick)
        {
            int abs = axisValue == short.MinValue ? short.MaxValue : Math.Abs(axisValue);
            if (StickMath.IsInsideDeadZone(abs, deadZone))
                return 0;

            double norm = (abs - deadZone) / (32767.0 - deadZone);
            if (norm < 0) norm = 0;
            if (norm > 1) norm = 1;

            int interval = (int)(SlowScrollIntervalMs - norm * (SlowScrollIntervalMs - FastScrollIntervalMs));
            if (now - lastTick < interval)
                return 0;

            lastTick = now;

            // At least one unit: a full-notch floor made drift just past the deadzone the fastest scroll.
            int delta = Math.Max(1, (int)(WheelNotch * norm));

            return axisValue > 0 ? delta : -delta;
        }

        // Whoever listens shows the wheel. Without a listener there is no keyboard mode, as it would only
        // be a mouse that stopped working.
        public event Action<bool>? KeyboardModeChanged;

        private void SetKeyboardMode(bool enabled)
        {
            _keyboardMode = enabled;
            AppLog.Default.Info($"Keyboard mode {(enabled ? "enabled" : "disabled")}");
            KeyboardModeChanged?.Invoke(enabled);
        }

        // Raised on the poll thread with the tile's character each time a wheel letter is typed.
        public event Action<char>? DaisywheelKeyTyped;

        public bool HidHideReconnectNeeded => _passthrough.ReconnectNeeded;

        public event Action<PassthroughNotice>? PassthroughNoticeRaised
        {
            add => _passthrough.NoticeRaised += value;
            remove => _passthrough.NoticeRaised -= value;
        }

        // Enum.HasFlag boxes both the receiver and the argument on every call; at this loop's
        // ~125Hz cadence with a dozen-plus flags checked per tick, that's a steady stream of
        // avoidable GC pressure. PadButtons is a plain int-backed [Flags] enum, so a bitwise
        // check is both cheaper and allocation-free.
        private bool WasPressed(PadButtons current, PadButtons flag) =>
            (current & flag) != 0 && (_prevButtons & flag) == 0;

        internal void ProcessButtons(PadState pad)
        {
            var buttons = pad.Buttons;

            bool A_down = (buttons & PadButtons.A) != 0;

            bool B_pressed = WasPressed(buttons, PadButtons.B);
            bool X_pressed = WasPressed(buttons, PadButtons.X);
            bool Y_pressed = WasPressed(buttons, PadButtons.Y);
            bool LB_pressed = WasPressed(buttons, PadButtons.LeftShoulder);
            bool RB_pressed = WasPressed(buttons, PadButtons.RightShoulder);
            bool Back_pressed = WasPressed(buttons, PadButtons.Back);
            bool Start_pressed = WasPressed(buttons, PadButtons.Start);
            bool Up_pressed = WasPressed(buttons, PadButtons.DPadUp);
            bool Down_pressed = WasPressed(buttons, PadButtons.DPadDown);
            bool Left_pressed = WasPressed(buttons, PadButtons.DPadLeft);
            bool Right_pressed = WasPressed(buttons, PadButtons.DPadRight);
            bool LS_pressed = WasPressed(buttons, PadButtons.LeftThumb);
            bool RS_pressed = WasPressed(buttons, PadButtons.RightThumb);

            if (LS_pressed && KeyboardModeChanged is not null)
                SetKeyboardMode(!_keyboardMode);

            // Driven directly off current state (not edges) so the button can never get stuck
            // down if keyboard mode is toggled while A or the touchpad is still held.
            _input.SetLeftButtonState(!_keyboardMode && (A_down || _touchpadHoldsLeft));

            // On release, where the taskbar acts on the click.
            if (!_keyboardMode && !A_down && (_prevButtons & PadButtons.A) != 0)
                OnControllerClick();

            if (!_keyboardMode)
            {
                bool RT_down = IsTriggerDown(pad.RightTrigger, _rtWasDown);
                _rtWasDown = RT_down;
                bool LT_down = IsTriggerDown(pad.LeftTrigger, _ltWasDown);
                _ltWasDown = LT_down;

                // Each combo's D-pad press is consumed, so it doesn't also reach the app as an arrow key.
                if (SoundOutputCombo(RT_down, Up_pressed, Down_pressed) is { } direction)
                {
                    CycleSoundOutput(direction);
                    Up_pressed = false;
                    Down_pressed = false;
                }

                StepVolume(VolumeCombo(
                    LT_down && !RT_down, (buttons & PadButtons.DPadUp) != 0, (buttons & PadButtons.DPadDown) != 0));
                if (LT_down)
                {
                    Up_pressed = false;
                    Down_pressed = false;
                }

                if (B_pressed && !_fullscreen.Streaming)
                    _input.SendKey(VirtualKey.Backspace);
                else if (B_pressed)
                    _input.SendKey(VirtualKey.Escape);

                // 'S' is only bound to Skip Intro for actual streaming services - see the
                // Streaming computation in FullscreenWatcher. Generic fullscreen apps (VLC, Steam,
                // Explorer, etc.) fall through to a plain right-click instead.
                if (X_pressed && _fullscreen.Streaming)
                    _input.SendKey(VirtualKey.S);
                else if (X_pressed)
                    _input.RightClick();

                if (Y_pressed)
                    _input.SendKey(VirtualKey.MediaPlayPause);

                if (_fullscreen.Watching || _fullscreen.Streaming)
                {
                    if (Up_pressed)
                        _input.SendKey(VirtualKey.Up);
                    if (Down_pressed)
                        _input.SendKey(VirtualKey.Down);
                    if (Left_pressed)
                        _input.SendKey(VirtualKey.Left);
                    if (Right_pressed)
                        _input.SendKey(VirtualKey.Right);

                    // Netflix's documented shortcut for previous/next episode.
                    if (LB_pressed)
                        _input.SendKeyWithModifier(VirtualKey.Shift, VirtualKey.Left);
                    if (RB_pressed)
                        _input.SendKeyWithModifier(VirtualKey.Shift, VirtualKey.Right);
                }
                if (RS_pressed && !A_down)
                    _input.LeftClickWithModifier(VirtualKey.Control);
            }

            if (Start_pressed)
                _input.SendKey(VirtualKey.Enter);

            if (Back_pressed)
                _input.SendKey(VirtualKey.Escape);

            _prevButtons = buttons;
        }

        private const byte TriggerPressThreshold = 160;
        private const byte TriggerReleaseThreshold = 120;

        // Hysteresis: once down, a trigger stays down until clearly released.
        internal static bool IsTriggerDown(byte raw, bool wasDown) =>
            wasDown ? raw > TriggerReleaseThreshold : raw >= TriggerPressThreshold;

        // RT held + D-pad Up/Down; null when this frame isn't that combo.
        internal static CycleDirection? SoundOutputCombo(bool rtDown, bool upPressed, bool downPressed) =>
            !rtDown ? null
            : upPressed ? CycleDirection.Next
            : downPressed ? CycleDirection.Previous
            : null;

        // LT held + D-pad Up/Down held; null when this frame isn't that combo. Up wins if both are held.
        internal static VolumeStep? VolumeCombo(bool ltDown, bool upHeld, bool downHeld) =>
            !ltDown ? null
            : upHeld ? VolumeStep.Up
            : downHeld ? VolumeStep.Down
            : null;

        private void StepVolume(VolumeStep? held)
        {
            bool isRepeat = held == _volumeHeld;
            if (!isRepeat)
            {
                _volumeHeld = held;
                _volumeRepeat.Reset();
            }

            if (held is not { } step || !_volumeRepeat.Fires(held: true))
                return;

            // Off the poll thread, like CycleSoundOutput; set directly rather than by volume key so
            // the new level is known and can be shown.
            void Report(VolumeLevel? level) => VolumeChanged?.Invoke(level);
            _ = Task.Run(() =>
            {
                if (isRepeat)
                    _volume.Repeat(step, Report);
                else
                    _volume.Step(step, Report);
            });
        }

        // Off the poll thread: Windows can take a moment to switch, and the cursor mustn't stall meanwhile.
        private void CycleSoundOutput(CycleDirection direction) => _ = Task.Run(() =>
        {
            // Not inside the call: without a listener, ?. would skip the switch as well.
            var chosen = _soundOutputs.Cycle(direction);
            SoundOutputChanged?.Invoke(chosen);
        });

        internal void ProcessKeyboardMode(PadState pad)
        {
            _touchpadMouse.Reset();
            _touchpadHoldsLeft = false;
            var buttons = pad.Buttons;

            bool LB_pressed = WasPressed(buttons, PadButtons.LeftShoulder);
            bool RB_pressed = WasPressed(buttons, PadButtons.RightShoulder);

            byte LT_raw = pad.LeftTrigger;
            byte RT_raw = pad.RightTrigger;

            bool LT_down = IsTriggerDown(LT_raw, _ltWasDown);
            bool RT_down = IsTriggerDown(RT_raw, _rtWasDown);

            // edge: only once per pull above the press threshold
            bool LT_pressed = LT_down && !_ltWasDown;
            bool RT_pressed = RT_down && !_rtWasDown;

            _ltWasDown = LT_down;
            _rtWasDown = RT_down;

            bool A_pressed = WasPressed(buttons, PadButtons.A);
            bool B_pressed = WasPressed(buttons, PadButtons.B);
            bool X_pressed = WasPressed(buttons, PadButtons.X);
            bool Y_pressed = WasPressed(buttons, PadButtons.Y);

            bool Left_pressed = WasPressed(buttons, PadButtons.DPadLeft);
            bool Right_pressed = WasPressed(buttons, PadButtons.DPadRight);

            if (Left_pressed || LT_pressed)
            {
                _keyboardLayer = (_keyboardLayer + 2) % 3;   // backwards (0<-1<-2)
                _slotIndex = 0;
            }
            if (Right_pressed || RT_pressed)
            {
                _keyboardLayer = (_keyboardLayer + 1) % 3;   // forwards (0->1->2)
                _slotIndex = 0;
            }

            if (X_pressed)
            {
                // Backspace
                _input.SendKey(VirtualKey.Backspace);
                return;
            }

            if (Y_pressed)
            {
                // Space
                _input.SendKey(VirtualKey.Space);
                return;
            }

            if (B_pressed)
            {
                // Period
                _input.SendKey(VirtualKey.Period);
                return;
            }

            bool typePressed = A_pressed || WasPressed(buttons, PadButtons.TouchpadClick);
            int previous = _currentSector;
            int sector = ComputeSector(pad.LeftThumbX, pad.LeftThumbY, KeyboardDeadZone, previous);
            var touch = pad.TouchActive ? MapTouchToWheel(pad.TouchX, pad.TouchY, _keyboardLayer, previous) : null;

            // The sector is published once per tick: the overlay reads it from another thread, so a
            // passing "nothing selected" would show as a flicker.
            if (TouchDrivesWheel(sector, touch))
            {
                var selection = touch!.Value;
                _slotIndex = selection.Ring;
                _currentSector = selection.Sector;
                if (typePressed)
                    EmitDaisywheelKey(_keyboardLayer, selection.Sector, selection.Ring);
                return;
            }

            // Clamped before the sector is published so the overlay never highlights an empty slot.
            if (sector >= 0)
                _slotIndex = ClampSlot(_keyboardLayer, sector, _slotIndex);
            _currentSector = sector;

            if (sector < 0)
                return;
            int count = GetEntryCount(_keyboardLayer, sector);
            if (count == 0)
                return;

            if (RB_pressed)
                _slotIndex = (_slotIndex + 1) % count;

            if (LB_pressed)
                _slotIndex = (_slotIndex - 1 + count) % count;

            if (typePressed)
                EmitDaisywheelKey(_keyboardLayer, sector, _slotIndex);
        }

        // The stick wins while pushed, so a finger resting on the pad only to press it can't move the selection.
        internal static bool TouchDrivesWheel(int stickSector, WheelSelection? touch) =>
            stickSector < 0 && touch is not null;

        private void EmitDaisywheelKey(int layer, int sector, int index)
        {
            var entry = Daisywheel.Layout[layer, sector, index];
            if (entry.Key == VirtualKey.None)
                return;
            if (entry.HasMod)
            {
                _input.SendKeyWithModifier(VirtualKey.Shift, entry.Key);
            }
            else
            {
                _input.SendKey(entry.Key);
            }

            DaisywheelKeyTyped?.Invoke(entry.Display);
        }
        private static int GetEntryCount(int layer, int sector)
        {
            int count = 0;
            for (int i = 0; i < 4; i++)
            {
                if (Daisywheel.Layout[layer, sector, i].Key != VirtualKey.None)
                    count++;
            }
            return count;
        }

        // A ring picked in a fuller sector (or on the touchpad) carries over to the sector the stick moves to.
        internal static int ClampSlot(int layer, int sector, int slot)
        {
            int count = GetEntryCount(layer, sector);
            return count == 0 ? 0 : Math.Min(slot, count - 1);
        }

        // Inner part of the touchpad, as a fraction of its half-size, that selects nothing.
        private const float TouchCentreDeadZone = 0.2f;

        // The touchpad's centre is the wheel's centre: the finger's angle picks the sector the same
        // way the stick does, and its distance out picks the ring.
        internal static WheelSelection? MapTouchToWheel(float x, float y, int layer, int current)
        {
            float nx = (x - 0.5f) * 2f;
            float ny = (0.5f - y) * 2f;
            double radius = Math.Min(1.0, Math.Sqrt(nx * nx + ny * ny));
            if (radius < TouchCentreDeadZone)
                return null;

            int sector = ComputeSector((short)(nx * short.MaxValue), (short)(ny * short.MaxValue), deadZone: 0, current);
            int count = GetEntryCount(layer, sector);
            if (count == 0)
                return null;

            int ring = (int)((radius - TouchCentreDeadZone) / (1 - TouchCentreDeadZone) * count);
            return new WheelSelection(sector, Math.Min(ring, count - 1));
        }

        // How far past its edge the current sector still holds the selection, so a stick or finger
        // resting on a boundary doesn't flicker between two sectors.
        private const double SectorHoldDegrees = 5.0;

        // Pure geometry, split out from the poll loop so it's directly testable: KeyboardDeadZone
        // reads AppSettings.Instance, which lazily loads the real settings.json from disk on
        // first touch - not something a test should depend on. Mirrors the same
        // pure-core-plus-stateful-wrapper split as ComputeHoldRamp below.
        internal static int ComputeSector(short lx, short ly, int deadZone, int current)
        {
            if (StickMath.IsInsideDeadZone(StickMath.Magnitude(lx, ly), deadZone))
                return -1;

            double angleRad = Math.Atan2(ly, lx);
            double angleDeg = angleRad * (180.0 / Math.PI);

            // Now angleDeg is standard: 0° = right, 90° = up, 180° = left, 270° = down

            // Center sector 0 at 90° (up), then wrap to [0, 360)
            angleDeg -= 90.0;
            if (angleDeg < 0) angleDeg += 360.0;

            if (current >= 0 && Math.Abs(Math.IEEERemainder(angleDeg - current * 45.0, 360.0)) < 22.5 + SectorHoldDegrees)
                return current;

            // Each sector is 45°. Using +22.5 shifts to center each sector.
            int sector = (int)Math.Floor((angleDeg + 22.5) / 45.0);

            if (sector < 0 || sector >= 8)
                sector = 0;

            return sector;
        }
    }
}
