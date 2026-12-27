namespace ControllerMagic;

// Something the user has to know or act on; raised off the UI thread.
internal enum PassthroughNotice
{
    TurnedOffBySafetyCutoff,
}

internal readonly record struct PassthroughTarget(bool Hiding, bool BlockConnections);

// Sits alongside ControllerPoller's existing read path (SDL -> PadState): while active, the
// real pad is cloaked (via IHidHide) from everything but this app, so only the app's own
// bindings act on it and Steam's Guide button can't open Big Picture. A fullscreen game suspends
// this, un-hiding the pad so the game reads it directly.
internal sealed class GamepadPassthroughController
{
    private readonly IHidHide _hidHide;
    private readonly TimeProvider _clock;
    private readonly Func<bool> _settingOn;
    private readonly Func<Action, Task> _runInBackground;
    private readonly Func<IHidHide, DriverStatus> _detectDrivers;

    private volatile bool _fullscreenSuspended;
    // volatile bool, not a DriverStatus struct field: written from background tasks (the first-
    // tick probe, and Settings after a successful install) and read from the poll thread every
    // tick, so it needs to be a single primitive to be safely volatile.
    private volatile bool _driversReady;
    private bool _startupResetDone;
    // What's really in place, never what was asked for: a failed cloak must not read as hidden.
    private volatile bool _cloaked;
    // Only the poll thread starts transitions, and only once the previous one has finished.
    private Task _transition = Task.CompletedTask;
    // Once set (under the gate), nothing may cloak again: a transition still running
    // when Shutdown uncloaks would otherwise leave the pad hidden after exit.
    private readonly Lock _shutdownGate = new();
    private volatile bool _shutDown;
    private static readonly TimeSpan ShutdownWait = TimeSpan.FromSeconds(2);
    // Every open pad, in use or not, so each keeps what was true when it arrived. Poll thread only.
    private readonly List<Connection> _connections = [];
    // Written on the poll thread, read by Settings.
    private volatile bool _reconnectNeeded;

    public event Action<PassthroughNotice>? NoticeRaised;

    // A connected controller is still visible to apps that opened it before it was hidden, until it reconnects.
    public bool ReconnectNeeded => _reconnectNeeded;

    // Safety cutoff, kept as defense-in-depth even after the leak below was root-caused and
    // fixed: a real session hit Windows' ~10,000-per-process USER-object ceiling within seconds
    // of a controller being connected, severely enough to break the tray menu and every dialog
    // with no in-app way left to recover. Root cause turned out to be unrelated to this feature
    // entirely - the history in Sdl3PadReader's constructor - but the failure mode was bad enough that this
    // proactive cutoff stays: if USER objects ever climb again for any other reason, this
    // degrades it to "the feature turns itself off" instead of "the whole app UI stops working."
    private readonly Func<uint> _userObjectCount;
    private long? _lastResourceCheck;
    private static readonly TimeSpan ResourceCheckInterval = TimeSpan.FromMilliseconds(500);
    private const uint UserObjectSafetyThreshold = 5000;
    private bool _thresholdLogged;

    // Logs the process's window-handle counts, so a leak shows which transition it came with.
    private readonly Action<string> _logResourceUsage;

    internal GamepadPassthroughController(
        IHidHide hidHide, TimeProvider clock,
        Func<bool> settingOn, Func<Action, Task> runInBackground, Func<IHidHide, DriverStatus> detectDrivers,
        Func<uint> userObjectCount, Action<string> logResourceUsage)
    {
        _userObjectCount = userObjectCount;
        _logResourceUsage = logResourceUsage;
        _hidHide = hidHide;
        _clock = clock;
        _settingOn = settingOn;
        _runInBackground = runInBackground;
        _detectDrivers = detectDrivers;
    }

    // Pure policy, isolated from driver I/O so it's directly testable: the feature only ever
    // runs with the setting on, HidHide actually present, and no fullscreen exclusion zone
    // currently suppressing it.
    internal static bool ComputeShouldBeActive(bool settingOn, bool driversReady, bool fullscreenSuspended) =>
        settingOn && driversReady && !fullscreenSuspended;

    // Hiding doesn't wait for a controller: HidHide only filters opens made after it starts, so a
    // pad has to arrive already hidden or Steam and the system grab it first.
    internal static PassthroughTarget ComputeTarget(
        bool settingOn, bool driversReady, bool fullscreenSuspended, bool unblockedConnections) =>
        ComputeShouldBeActive(settingOn, driversReady, fullscreenSuspended)
            ? new PassthroughTarget(Hiding: true, BlockConnections: unblockedConnections)
            : default;

    // Only a connection that arrived while cloaked and already block-listed is hidden from everyone.
    internal static bool ShouldAskToReconnect(bool cloakedAtArrival, bool wasAlreadyBlocked) =>
        !(cloakedAtArrival && wasAlreadyBlocked);

    // Called once at construction (fire-and-forget, off the UI thread) and again from Settings
    // right after a successful driver install - never on a timer.
    public void RefreshDriverStatus()
    {
        var status = _detectDrivers(_hidHide);
        _driversReady = status.HidHideInstalled;
    }

    // Run before SDL first lists devices: a pad an earlier run left hidden must already be visible
    // to this process then, not only from its first cloak transition onwards.
    public void AllowListBeforeDeviceScan()
    {
        if (_settingOn() && _hidHide.IsInstalled)
            _hidHide.EnsureAppAllowListed();
    }

    // For Settings' toggle-enablement check: runs the same detection off the calling thread so a
    // UI-thread caller never blocks on it.
    public Task<DriverStatus> DetectDriverStatusAsync(CancellationToken ct = default) =>
        Task.Run(() => _detectDrivers(_hidHide), ct);

    public void SetFullscreenSuspended(bool suspended) => _fullscreenSuspended = suspended;

    // Whether the pad is, or is about to be, hidden: a fullscreen game must get it back even before it arrives.
    public bool HidesPad => _cloaked || ComputeShouldBeActive(_settingOn(), _driversReady, fullscreenSuspended: false);

    // Takes every open pad, so one is hidden from its arrival and not only once it is picked up.
    public void Tick(IReadOnlyList<PadConnection> openPads)
    {
        if (_shutDown)
            return;

        if (!_startupResetDone)
        {
            _startupResetDone = true;
            // Crash/force-kill recovery: clear cloaking a previous run left on before evaluating
            // anything else. Cloaking is one system-wide switch, so with the setting off it may
            // belong to another tool and stays as it is. Held as the transition so the first
            // cloak can't land before this uncloak.
            bool ownsCloaking = _settingOn();
            _transition = _runInBackground(() =>
            {
                // A failure is logged by the bridge; the first transition sets the state it needs anyway.
                if (ownsCloaking)
                    _ = _hidHide.SetCloakingEnabled(false);
                RefreshDriverStatus();
            });
        }

        TrackConnections(openPads);

        if (_transition.IsCompleted)
            StartTransitionIfNeeded();

        _reconnectNeeded = AnyNeedsReconnect();

        // Runs every tick regardless of active state, not just while hiding: a real
        // session showed the USER-object count keep climbing well past the safety threshold even
        // several seconds *after* this had already turned the feature off, which the previous
        // version of this check - nested inside "only while active" - had no visibility into at
        // all once it disabled itself. Keeping it always-on can't undo an already-leaked handle,
        // but it does mean a still-unexplained leak elsewhere always gets logged instead of
        // silently continuing unobserved the moment this feature stops being the obvious suspect.
        CheckResourceSafety();
    }

    private void StartTransitionIfNeeded()
    {
        if (_cloakLost)
        {
            if (!CloakRetryPending())
                _transition = _runInBackground(UndoLostCloak);
            return;
        }

        var target = ComputeTarget(_settingOn(), _driversReady, _fullscreenSuspended, HasUnblockedConnection());
        var current = new PassthroughTarget(_cloaked, BlockConnections: false);
        if (target == current || (target.Hiding != current.Hiding && CloakRetryPending()))
            return;

        Connection[] toBlock = target.BlockConnections ? [.. _connections.Where(static c => !c.BlockAttempted)] : [];
        _transition = RunTransition(current, target, toBlock);
    }

    // Kept apart so its closure is allocated per transition, not on every tick.
    private Task RunTransition(PassthroughTarget current, PassthroughTarget target, Connection[] toBlock) =>
        _runInBackground(() => ApplyTransition(current, target, toBlock));

    private bool AnyNeedsReconnect()
    {
        foreach (var connection in _connections)
        {
            if (connection.ReconnectNeeded)
                return true;
        }

        return false;
    }

    private bool HasUnblockedConnection()
    {
        foreach (var connection in _connections)
        {
            if (!connection.BlockAttempted)
                return true;
        }

        return false;
    }

    // A failed cloak or uncloak is retried after this, doubling with each further failure up to
    // MaxCloakRetryDelay, rather than on every 8 ms tick.
    internal static readonly TimeSpan CloakRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxCloakRetryDelay = TimeSpan.FromMinutes(1);

    // Written under _shutdownGate, read by the poll thread without it; _cloakFailedAt is 0 when nothing failed.
    private long _cloakFailedAt;
    private int _cloakFailures;

    private bool CloakRetryPending()
    {
        long failedAt = Volatile.Read(ref _cloakFailedAt);
        if (failedAt == 0)
            return false;

        int doublings = Math.Min(Volatile.Read(ref _cloakFailures) - 1, 6);
        var delay = TimeSpan.FromTicks(Math.Min(CloakRetryDelay.Ticks << doublings, MaxCloakRetryDelay.Ticks));
        return _clock.GetElapsedTime(failedAt) < delay;
    }

    // Runs every tick, so it allocates only when a pad arrives.
    private void TrackConnections(IReadOnlyList<PadConnection> openPads)
    {
        for (int i = _connections.Count - 1; i >= 0; i--)
        {
            if (!IsOpen(_connections[i].Serial, openPads))
                _connections.RemoveAt(i);
        }

        for (int i = 0; i < openPads.Count; i++)
        {
            var pad = openPads[i];
            if (pad.Identity is { IsValid: true } device && Find(pad.Serial) is null)
                _connections.Add(new Connection(pad.Serial, device, cloakedAtArrival: _cloaked));
        }
    }

    private static bool IsOpen(int serial, IReadOnlyList<PadConnection> openPads)
    {
        for (int i = 0; i < openPads.Count; i++)
        {
            if (openPads[i].Serial == serial)
                return true;
        }

        return false;
    }

    private Connection? Find(int serial)
    {
        foreach (var connection in _connections)
        {
            if (connection.Serial == serial)
                return connection;
        }

        return null;
    }

    private void CheckResourceSafety()
    {
        // Monotonic, so setting the system clock back can't pause the check.
        if (_lastResourceCheck is { } last && _clock.GetElapsedTime(last) < ResourceCheckInterval)
            return;
        _lastResourceCheck = _clock.GetTimestamp();

        uint userObjects = _userObjectCount();
        if (userObjects < UserObjectSafetyThreshold)
        {
            _thresholdLogged = false;
            return;
        }

        // Logged once per crossing, not every 500ms for as long as it stays above the threshold -
        // a leaked USER object has no way to un-leak itself, so repeating this wouldn't add
        // information, just noise.
        if (_thresholdLogged)
            return;
        _thresholdLogged = true;

        if (!_cloaked)
        {
            AppLog.Default.Error(
                $"GamepadPassthroughController: USER object count ({userObjects}) crossed the safety threshold " +
                "while \"Use HidHide\" was already off - whatever is leaking isn't limited to this feature's own " +
                "active state.");
            return;
        }

        AppLog.Default.Error(
            $"GamepadPassthroughController: USER object count ({userObjects}) crossed the safety threshold while " +
            "active - turning \"Use HidHide\" off automatically to avoid exhausting the process's window-handle " +
            "quota.");

        // The next Tick sees the setting off and stands everything down through the normal path.
        AppSettings.Instance.UseHidHide = false;
        AppSettings.Instance.Save();
        NoticeRaised?.Invoke(PassthroughNotice.TurnedOffBySafetyCutoff);
    }

    // Blocks before cloaking so a newly hidden device never has an unfiltered moment. Turning
    // off only flips the cloak flag - allow-list and block-list entries stay so re-activating is instant.
    private void ApplyTransition(PassthroughTarget current, PassthroughTarget target, Connection[] toBlock)
    {
        if (_shutDown)
            return;

        try
        {
            _logResourceUsage($"before-transition {current} -> {target}");

            if (target.Hiding && !current.Hiding)
                _hidHide.EnsureAppAllowListed();

            BlockConnections(toBlock);

            SetCloaked(target.Hiding);

            _logResourceUsage("after-transition");
        }
        catch (Exception ex)
        {
            AppLog.Default.Warning($"GamepadPassthroughController: transition {current} -> {target} failed", ex);
        }
    }

    // _cloaked changes when HidHide took the change, or when a lost one is undone; a failure is retried, backing off from
    // CloakRetryDelay.
    private void SetCloaked(bool cloaked)
    {
        lock (_shutdownGate)
        {
            if (cloaked == _cloaked || (cloaked && _shutDown))
                return;

            if (!_hidHide.SetCloakingEnabled(cloaked))
            {
                RecordCloakFailure();
                return;
            }

            Volatile.Write(ref _cloakFailures, 0);
            Volatile.Write(ref _cloakFailedAt, 0);
            _cloaked = cloaked;
            _cloakedAt = _clock.GetTimestamp();
        }
    }

    private void RecordCloakFailure()
    {
        Volatile.Write(ref _cloakFailures, _cloakFailures + 1);
        Volatile.Write(ref _cloakFailedAt, _clock.GetTimestamp());
    }

    // Set until the hiding that failed is undone.
    private volatile bool _cloakLost;
    // Both under _shutdownGate.
    private long _cloakedAt;
    private int _cloakLosses;
    private static readonly TimeSpan LastingCloak = TimeSpan.FromMinutes(2);

    // For a hiding that stopped working by itself: it is undone, as part of it may still be in place, and
    // tried again like after a failure. Called on the poll thread.
    public void CloakLost() => _cloakLost = true;

    // Losses count up like failures, although each new try hides at first; otherwise a pad would reconnect
    // every second.
    private void UndoLostCloak()
    {
        lock (_shutdownGate)
        {
            if (_shutDown)
                return;

            if (_hidHide.SetCloakingEnabled(false))
            {
                _cloaked = false;
                _cloakLost = false;
                _cloakLosses = _clock.GetElapsedTime(_cloakedAt) >= LastingCloak ? 0 : _cloakLosses;
                Volatile.Write(ref _cloakFailures, _cloakLosses++);
            }

            RecordCloakFailure();
        }
    }

    // Blocking one XInput slot blocks every XInput pad, so the others in the batch read as already
    // blocked though they were just as visible when they arrived.
    private void BlockConnections(Connection[] connections)
    {
        bool xinputJustBlocked = false;
        foreach (var connection in connections)
        {
            var device = connection.Device;
            var result = _hidHide.BlockDevice(device.InterfacePath);
            if (PhysicalDeviceIdentity.IsXInputPlaceholderPath(device.InterfacePath))
            {
                xinputJustBlocked |= result == BlockResult.NewlyBlocked;
                if (xinputJustBlocked && result == BlockResult.AlreadyBlocked)
                    result = BlockResult.NewlyBlocked;
            }

            AppLog.Default.Info(
                $"GamepadPassthroughController: block {device.VendorId:X4}:{device.ProductId:X4} -> {result} " +
                $"(cloaked at arrival: {connection.CloakedAtArrival})");

            connection.ReconnectNeeded = result is BlockResult.AlreadyBlocked or BlockResult.NewlyBlocked
                && ShouldAskToReconnect(connection.CloakedAtArrival, result == BlockResult.AlreadyBlocked);
            connection.BlockAttempted = true;
        }
    }

    // One SDL open of a physical pad; blocking is attempted once per connection.
    private sealed class Connection(int serial, PhysicalDeviceIdentity device, bool cloakedAtArrival)
    {
        private volatile bool _blockAttempted;
        private volatile bool _reconnectNeeded;

        public int Serial { get; } = serial;
        public PhysicalDeviceIdentity Device { get; } = device;
        public bool CloakedAtArrival { get; } = cloakedAtArrival;

        public bool BlockAttempted
        {
            get => _blockAttempted;
            set => _blockAttempted = value;
        }

        public bool ReconnectNeeded
        {
            get => _reconnectNeeded;
            set => _reconnectNeeded = value;
        }
    }

    // Best-effort, called from ControllerPoller.Loop's finally block right before the poll
    // thread exits - covers both the ordinary clean-exit path (Stop() joins this thread) and a
    // same-process crash on the poll thread. A short synchronous wait here is a deliberate,
    // narrow exception to "never block on async": this is a genuine shutdown boundary, and the
    // guaranteed startup reset above is what actually keeps a missed shutdown from mattering.
    // Final: after this, Tick does nothing.
    public void Shutdown()
    {
        lock (_shutdownGate)
        {
            if (_shutDown)
                return;
            _shutDown = true;
        }

        try
        {
            if (!_transition.Wait(ShutdownWait))
                AppLog.Default.Warning("GamepadPassthroughController: a transition was still running at shutdown");

            lock (_shutdownGate)
            {
                // Another tool's cloaking is left alone, as at startup. A failure is logged by the
                // bridge and cleared by the next launch's startup reset.
                if (_cloaked || _settingOn())
                    _ = _hidHide.SetCloakingEnabled(false);
                _cloaked = false;
            }
        }
        catch (Exception ex)
        {
            AppLog.Default.Warning("GamepadPassthroughController: error during shutdown cleanup", ex);
        }
    }
}
