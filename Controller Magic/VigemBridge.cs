using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using Nefarius.ViGEm.Client.Targets.Xbox360.Exceptions;

namespace ControllerMagic;

// The virtual pad operations passthrough needs, so its state machine can run against a fake in tests.
internal interface IVirtualPad : IDisposable
{
    bool IsConnected { get; }
    int ExcludedXInputSlots { get; }
    bool TryConnect();
    void SubmitReport(PadState pad, bool includeStickAndDpad = true);
    void Disconnect();
}

// Owns one virtual Xbox 360 controller for the lifetime of the "suppress Guide button" mode.
// AutoSubmitReport is turned off so a whole PadState lands as one USB report instead of one
// report per SetButtonState/SetAxisValue call.
internal sealed class VigemBridge : IVirtualPad
{
    private const int AllXInputSlots = 0b1111;
    private static readonly TimeSpan UserIndexQueryInterval = TimeSpan.FromMilliseconds(100);

    // Reports and the slot query come from the poll thread while connects and disconnects come
    // from a transition's pool thread; the gate keeps a handle from being freed while in use.
    private readonly Lock _gate = new();
    private readonly Func<IDisposable> _createClient;
    private readonly Func<IDisposable, IXbox360Controller> _createController;
    private readonly Func<int> _connectedXInputSlots;
    private readonly TimeProvider _clock;
    private IDisposable? _client;
    private volatile IXbox360Controller? _controller;
    private int _slotsInUseBeforeConnect;
    private int? _userIndex;
    private bool _userIndexRejected;
    private long? _lastUserIndexQuery;
    // What to exclude while the pad exists but isn't published: during Connect() and Disconnect().
    private int _excludedWhileUnpublished;
    // Null until the current connection's first report, so a new connection always gets one.
    private Report? _lastSent;

    private readonly record struct Report(
        ushort Buttons, short LeftThumbX, short LeftThumbY, short RightThumbX, short RightThumbY, byte LeftTrigger, byte RightTrigger);

    public VigemBridge()
        : this(() => new ViGEmClient(), client => ((ViGEmClient)client).CreateXbox360Controller(),
            XInputPadReader.ConnectedSlots, TimeProvider.System)
    {
    }

    internal VigemBridge(
        Func<IDisposable> createClient, Func<IDisposable, IXbox360Controller> createController,
        Func<int> connectedXInputSlots, TimeProvider clock)
    {
        _createClient = createClient;
        _createController = createController;
        _connectedXInputSlots = connectedXInputSlots;
        _clock = clock;
    }

    public bool IsConnected => _controller != null;

    // XInput slots that may hold this virtual pad, as a bit per slot; read every poll tick.
    // ViGEmBus reports the slot some time after Connect() (IXbox360Controller.UserIndex throws
    // Xbox360UserIndexNotReportedException until then), so until it does, every slot that was free
    // before connecting counts - otherwise XInput reads this app's own pad back as the real one.
    // The slot is asked for at a low rate and kept once known, since the ask throws until then.
    public int ExcludedXInputSlots
    {
        get
        {
            lock (_gate)
            {
                if (_controller == null)
                    return _excludedWhileUnpublished;

                if (_userIndex is null && !_userIndexRejected
                    && (_lastUserIndexQuery is not { } asked || _clock.GetElapsedTime(asked) >= UserIndexQueryInterval))
                {
                    AcceptUserIndex(QueryUserIndex(_controller));
                    _lastUserIndexQuery = _clock.GetTimestamp();
                }

                return ExclusionUnderGate();
            }
        }
    }

    private int ExclusionUnderGate() => _userIndex is int slot ? 1 << slot : FreeSlots(_slotsInUseBeforeConnect);

    private static int FreeSlots(int slotsInUse) => ~slotsInUse & AllXInputSlots;

    // A slot a real pad held before connecting can't be the virtual pad's, so such a report is
    // distrusted for the whole connection: excluding it alone would read the virtual pad back.
    private void AcceptUserIndex(int? slot)
    {
        if (slot is not int reported)
            return;

        string inUse = XInputPadReader.FormatSlots(_slotsInUseBeforeConnect);
        if (XInputPadReader.HasSlot(_slotsInUseBeforeConnect, reported))
        {
            _userIndexRejected = true;
            AppLog.Default.Warning($"VigemBridge: ViGEm reports XInput slot {reported} for the virtual pad, but a pad held it before connecting (slots in use: {inUse}); excluding every slot that was free instead");
            return;
        }

        _userIndex = reported;
        AppLog.Default.Info($"VigemBridge: the virtual pad is in XInput slot {reported} (slots in use before connecting: {inUse})");
    }

    private static int? QueryUserIndex(IXbox360Controller controller)
    {
        try
        {
            int slot = controller.UserIndex;
            return slot is >= 0 and <= 3 ? slot : null;
        }
        catch (Xbox360UserIndexNotReportedException)
        {
            return null;
        }
    }

    public bool TryConnect()
    {
        if (_controller != null)
            return true;

        IDisposable? client = null;
        IXbox360Controller? controller = null;
        int slotsInUseBeforeConnect;
        try
        {
            slotsInUseBeforeConnect = _connectedXInputSlots();
            client = _createClient();
            controller = _createController(client);
            controller.AutoSubmitReport = false;
            // XInput can show the pad before Connect() returns, so its candidate slots are excluded first.
            lock (_gate)
                _excludedWhileUnpublished = FreeSlots(slotsInUseBeforeConnect);
            controller.Connect();
        }
        catch (VigemBusNotFoundException ex)
        {
            AppLog.Default.Warning("VigemBridge: ViGEmBus driver not found", ex);
            ReleaseUnpublished(controller, client, wasConnected: false);
            return false;
        }
        catch (Exception ex)
        {
            AppLog.Default.Warning("VigemBridge: failed to connect a virtual controller", ex);
            ReleaseUnpublished(controller, client, wasConnected: false);
            return false;
        }

        // Built outside the gate so a slow driver call never holds up the poll thread.
        lock (_gate)
        {
            _client = client;
            _controller = controller;
            _slotsInUseBeforeConnect = slotsInUseBeforeConnect;
            _userIndex = null;
            _userIndexRejected = false;
            _lastUserIndexQuery = null;
            _lastSent = null;
            _excludedWhileUnpublished = 0;
        }

        return true;
    }

    // includeStickAndDpad=false keeps the left stick and D-pad neutral on the virtual pad while
    // this app's own stick-as-mouse control is active, so Windows' gamepad-driven UI focus
    // navigation (see VirtualPadReportMapper) doesn't fight with it. The right stick and triggers
    // are unaffected - only the D-pad and left stick drive that Windows feature.
    public void SubmitReport(PadState pad, bool includeStickAndDpad = true)
    {
        lock (_gate)
        {
            var controller = _controller;
            if (controller == null)
                return;

            var report = new Report(
                VirtualPadReportMapper.MapButtons(pad.Buttons, includeStickAndDpad),
                includeStickAndDpad ? pad.LeftThumbX : (short)0,
                includeStickAndDpad ? pad.LeftThumbY : (short)0,
                pad.RightThumbX, pad.RightThumbY, pad.LeftTrigger, pad.RightTrigger);

            // The target keeps its last report, so an unchanged one would only cost an IOCTL.
            if (report == _lastSent)
                return;

            try
            {
                controller.SetButtonsFull(report.Buttons);
                controller.SetAxisValue(Xbox360Axis.LeftThumbX, report.LeftThumbX);
                controller.SetAxisValue(Xbox360Axis.LeftThumbY, report.LeftThumbY);
                controller.SetAxisValue(Xbox360Axis.RightThumbX, report.RightThumbX);
                controller.SetAxisValue(Xbox360Axis.RightThumbY, report.RightThumbY);
                controller.SetSliderValue(Xbox360Slider.LeftTrigger, report.LeftTrigger);
                controller.SetSliderValue(Xbox360Slider.RightTrigger, report.RightTrigger);
                controller.SubmitReport();
                _lastSent = report;
                return;
            }
            catch (Exception ex)
            {
                AppLog.Default.Warning("VigemBridge: failed to submit a report; disconnecting", ex);
            }
        }

        Cleanup();
    }

    public void Disconnect() => Cleanup();

    // Detaches under the gate, then releases outside it: nothing else can reach the handles by
    // then. The pad's slots stay excluded until Disconnect() has removed it from XInput.
    private void Cleanup()
    {
        IDisposable? client;
        IXbox360Controller? controller;
        lock (_gate)
        {
            client = _client;
            controller = _controller;
            if (controller == null)
                return;

            _excludedWhileUnpublished = ExclusionUnderGate();
            _client = null;
            _controller = null;
            _lastSent = null;
        }

        ReleaseUnpublished(controller, client, wasConnected: true);
    }

    private void ReleaseUnpublished(IXbox360Controller? controller, IDisposable? client, bool wasConnected)
    {
        Release(controller, client, wasConnected);
        lock (_gate)
            _excludedWhileUnpublished = 0;
    }

    // The target's finalizer frees it through its client, so it's disposed first, while the
    // client is still alive; left to the finalizer it would run against a disposed client.
    private static void Release(IXbox360Controller? controller, IDisposable? client, bool wasConnected)
    {
        if (wasConnected)
        {
            try
            {
                controller?.Disconnect();
            }
            catch (Exception ex)
            {
                AppLog.Default.Warning("VigemBridge: error disconnecting the virtual controller", ex);
            }
        }

        try
        {
            (controller as IDisposable)?.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Default.Warning("VigemBridge: error disposing the virtual controller", ex);
        }

        try
        {
            client?.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Default.Warning("VigemBridge: error disposing the ViGEm client", ex);
        }
    }

    public void Dispose() => Cleanup();
}
