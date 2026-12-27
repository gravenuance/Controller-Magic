namespace ControllerMagic
{
    internal sealed class KeyboardOverlayForm : LayeredForm
    {
        private static readonly TimeSpan VerifyDelay = TimeSpan.FromMilliseconds(150);
        private static readonly TimeSpan TimerStallThreshold = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan UiStallThreshold = TimeSpan.FromMilliseconds(250);

        private readonly ControllerPoller _poller;
        private readonly TimeProvider _clock;
        private readonly System.Windows.Forms.Timer _timer;
        private long _lastTimerTickTimestamp;
        private readonly WheelHighlight _highlight;
        private readonly KeyEchoForm _keyEcho;
        private readonly WheelPainter _painter = new();

        public KeyboardOverlayForm(ControllerPoller poller, TimeProvider clock) : base(WheelLook.WindowSize)
        {
            Text = "KeyboardOverlayForm";
            _poller = poller;
            _clock = clock;
            _highlight = new WheelHighlight(clock);
            _lastTimerTickTimestamp = clock.GetTimestamp();
            // Owned, so it always sits above the wheel.
            _keyEcho = new KeyEchoForm(clock) { Owner = this };

            // Runs only while the keyboard is shown, to follow the selection and its fades.
            _timer = new System.Windows.Forms.Timer { Interval = 16 }; // ~60 FPS
            _timer.Tick += (_, __) =>
            {
                _lastTimerTickTimestamp = _clock.GetTimestamp();
                RedrawIfChanged();
            };
        }

        private void RedrawIfChanged()
        {
            var changed = _highlight.Advance(OverlayFrame.Of(_poller), WheelLook.WindowSize / 2f, WheelLook.WindowSize / 2f);
            if (changed is not { Count: 0 })
                Redraw(changed);
        }

        // Everything for null. False when Windows wouldn't show it.
        private bool Redraw(IReadOnlyList<Rectangle>? areas = null)
        {
            _painter.Draw(Canvas, _highlight, areas);
            return Present();
        }

        // Each open is a fresh show, which also puts the window back on top of every other
        // always-on-top window. Drawn first, so nothing of the previous open is seen.
        public void ShowKeyboard()
        {
            _highlight.Reset(OverlayFrame.Of(_poller));
            Redraw();
            if (!Visible)
                Show();
            OverlayWindowProbe.BringToTopmost(Handle);

            _lastTimerTickTimestamp = _clock.GetTimestamp();
            _timer.Start();
        }

        public void HideKeyboard()
        {
            _timer.Stop();
            _keyEcho.Stop();
            Hide();
        }

        // Shows the typed letter in the empty middle of the wheel, fading out.
        public void EchoKey(char letter)
        {
            if (Visible)
                _keyEcho.Echo(letter, new Point(Left + Width / 2, Top + Height / 2));
        }

        // Called as keyboard mode opens: lets a few frames render, then checks the window can really
        // be seen, and repairs and logs it only when it can't.
        public async Task VerifyVisibleAsync(TimeSpan uiDelay)
        {
            try
            {
                if (uiDelay > UiStallThreshold)
                    AppLog.Default.Warning($"KeyboardOverlay: UI thread took {uiDelay.TotalMilliseconds:F0}ms to react to keyboard mode");

                var problems = await CheckAfterFramesAsync().ConfigureAwait(true);
                if (problems is null or OverlayProblem.None)
                    return;

                AppLog.Default.Warning($"KeyboardOverlay: not visible ({problems}); recovering");
                Recover(problems.Value);

                var remaining = await CheckAfterFramesAsync().ConfigureAwait(true);
                if (remaining is null)
                    return;
                if (remaining == OverlayProblem.None)
                    AppLog.Default.Info("KeyboardOverlay: recovered");
                else
                    AppLog.Default.Warning($"KeyboardOverlay: still not visible after recovery ({remaining})");
            }
            catch (ObjectDisposedException)
            {
                // The app exited while waiting; nothing left to check.
            }
        }

        // Null when keyboard mode closed during the wait, since there's nothing left to judge.
        private async Task<OverlayProblem?> CheckAfterFramesAsync()
        {
            bool painted = Redraw();
            await Task.Delay(VerifyDelay, _clock).ConfigureAwait(true);
            if (!_poller.KeyboardMode)
                return null;

            bool timerTicking = _clock.GetElapsedTime(_lastTimerTickTimestamp) < TimerStallThreshold;
            var snapshot = OverlayWindowProbe.Capture(this, painted, timerTicking);
            var problems = OverlayHealth.Evaluate(snapshot);
            if (problems != OverlayProblem.None)
                AppLog.Default.Info($"KeyboardOverlay: {snapshot}, bounds {Bounds}");
            return problems;
        }

        private void Recover(OverlayProblem problems)
        {
            if (problems.HasFlag(OverlayProblem.TimerStalled))
            {
                _timer.Stop();
                _timer.Start();
            }

            // Re-showing makes the shell re-evaluate a window it hid or cloaked behind our back.
            if (problems.HasFlag(OverlayProblem.Hidden) || problems.HasFlag(OverlayProblem.Cloaked))
            {
                Hide();
                Show();
            }

            OverlayWindowProbe.BringToTopmost(Handle);
            Redraw();
        }

        // Windows would resize it for a screen with another scaling, but the wheel is drawn at fixed pixels.
        protected override bool OnGetDpiScaledSize(int deviceDpiOld, int deviceDpiNew, ref Size desiredSize)
        {
            desiredSize = Size;
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                _keyEcho.Dispose();
                _painter.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
