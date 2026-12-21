using SDL;
using static SDL.SDL3;

namespace ControllerMagic;

// Reads every controller (Xbox, PlayStation, Nintendo, third-party, wired or wireless) via SDL3's
// Gamepad API and hands out the one the user is holding. Unlike hand-rolled HID usage-page parsing,
// SDL ships a crowd-sourced, per-device-verified mapping database covering thousands of real
// controllers, so SDL_GAMEPAD_BUTTON_SOUTH etc. are already correct for the device's actual layout -
// no guessing axis order or hardcoding vendor-specific button swaps.
//
// SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS is required for a background tray app like this one:
// without it, SDL (like most input APIs) only updates controller state for the focused window.
//
// Not thread-safe by design: construct, use, and dispose this from a single dedicated thread
// (SDL's event queue is meant to be pumped consistently from one thread).
internal sealed unsafe class Sdl3PadReader : IDisposable
{
    private readonly TimeProvider _clock;
    private readonly bool _initialized;

    // Every connected pad stays open, since only a press on one shows that the user picked it up.
    private readonly List<SdlPad> _pads = [];
    private readonly List<PadConnection> _connections = [];
    private readonly List<PadReading> _readings = [];
    private readonly ActivePadSelector _selector;
    private SdlPad? _active;
    private int _lastSerial;

    private static readonly Color LightbarOff = Color.FromArgb(0, 0, 0);

    public Sdl3PadReader(TimeProvider clock)
    {
        _clock = clock;
        _selector = new ActivePadSelector(clock);

        SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");

        // SDL2's RAWINPUT driver leaked Windows USER objects (to the ~10,000-per-process ceiling,
        // breaking the tray menu and every dialog) by activating Windows.Gaming.Input for every
        // connected pad. This SDL3 has no Windows.Gaming.Input or Raw Input joystick code, so only
        // its remaining Windows backends can matter: GameInput is off, which leaves XInput for Xbox
        // pads, DirectInput, and HIDAPI for PlayStation and Nintendo pads.
        SDL_SetHint(SDL_HINT_JOYSTICK_GAMEINPUT, "0");

        // Over Bluetooth a DualSense starts in simple reports, which carry no touchpad data and
        // ignore lightbar changes; this switches it to enhanced reports until it reconnects.
        SDL_SetHint(SDL_HINT_JOYSTICK_ENHANCED_REPORTS, "1");

        // The player LEDs show battery instead of SDL's player-number pattern.
        SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_PS5_PLAYER_LED, "0");

        _initialized = SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD);
        if (!_initialized)
        {
            AppLog.Default.Error($"Sdl3PadReader: SDL_Init failed, so no controller will work: {SDL_GetError()}");
            return;
        }

        foreach (var type in IgnoredEvents)
            SDL_SetEventEnabled(type, false);
    }

    // State is read directly, so per-report input events would only cost a native call each to drain.
    // Device added/removed stay enabled: they drive opening and closing, and while they are on SDL
    // keeps updating joysticks as it pumps. The accelerometer event stays on as the report stamp.
    private static readonly SDL_EventType[] IgnoredEvents =
    [
        SDL_EventType.SDL_EVENT_JOYSTICK_AXIS_MOTION,
        SDL_EventType.SDL_EVENT_JOYSTICK_BALL_MOTION,
        SDL_EventType.SDL_EVENT_JOYSTICK_HAT_MOTION,
        SDL_EventType.SDL_EVENT_JOYSTICK_BUTTON_DOWN,
        SDL_EventType.SDL_EVENT_JOYSTICK_BUTTON_UP,
        SDL_EventType.SDL_EVENT_JOYSTICK_UPDATE_COMPLETE,
        SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION,
        SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN,
        SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP,
        SDL_EventType.SDL_EVENT_GAMEPAD_TOUCHPAD_DOWN,
        SDL_EventType.SDL_EVENT_GAMEPAD_TOUCHPAD_MOTION,
        SDL_EventType.SDL_EVENT_GAMEPAD_TOUCHPAD_UP,
        SDL_EventType.SDL_EVENT_GAMEPAD_UPDATE_COMPLETE,
    ];

    // The pad in the user's hands as of the last TryGetLatest; null when none is connected.
    public PadConnection? ActiveConnection => _active?.Connection;

    // Every open pad as of the last TryGetLatest, which refills this same list.
    public IReadOnlyList<PadConnection> Connections => _connections;

    public ulong? BluetoothAddress => _active?.BluetoothAddress;

    public BatteryLevel Battery => _active?.Battery ?? BatteryLevel.Unknown;

    // While true, TryGetLatest hands out a neutral pad that stands in for missing reports.
    public bool ReportsStopped => _active?.ReportsStopped ?? false;

    // Only the pad in use is lit, so the lights show which one that is.
    public void SetLightbar(Color color)
    {
        foreach (var pad in _pads)
            pad.SetLightbar(pad == _active ? color : LightbarOff);
    }

    public void SetPlayerLights(byte mask)
    {
        foreach (var pad in _pads)
            pad.SetPlayerLights(mask);
    }

    public void ReleaseLightbar()
    {
        foreach (var pad in _pads)
            pad.ReleaseLightbar();
    }

    // Call PumpEvents first: it is what brings each pad's state up to date.
    public bool TryGetLatest(out PadState state)
    {
        CloseDisconnected();

        _readings.Clear();
        _connections.Clear();
        foreach (var pad in _pads)
        {
            pad.Update();
            _connections.Add(pad.Connection);
            _readings.Add(new PadReading((uint)pad.Id, pad.State.Buttons, pad.HasOwnPath));
        }

        _active = _selector.Choose(_readings) is { } id ? Find((SDL_JoystickID)id) : null;
        state = _active?.State ?? default;
        return _active != null;
    }

    // Drains SDL's event queue, which also updates the pads' state, and opens pads that arrived.
    public void PumpEvents()
    {
        if (!_initialized)
            return;

        SDL_Event e;
        while (SDL_PollEvent(&e))
        {
            switch ((SDL_EventType)e.type)
            {
                case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED when Find(e.gdevice.which) is { } removed:
                    Close(removed);
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED or SDL_EventType.SDL_EVENT_JOYSTICK_ADDED:
                    _rescanPending = true;
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_SENSOR_UPDATE
                    when e.gsensor.sensor == (int)SDL_SensorType.SDL_SENSOR_ACCEL:
                    Find(e.gsensor.which)?.OnReportStamp(e.gsensor.sensor_timestamp);
                    break;
            }
        }

        if (_rescanPending || RetryOpenDue())
            OpenNewPads();
    }

    // Enumerating gamepads every tick costs several native calls; SDL reports arrivals (including
    // those present at init) as events instead.
    private bool _rescanPending = true;
    private long? _openFailedAt;
    private static readonly TimeSpan RetryOpenAfter = TimeSpan.FromSeconds(1);

    private bool RetryOpenDue() => _openFailedAt is { } failedAt && _clock.GetElapsedTime(failedAt) >= RetryOpenAfter;

    private void OpenNewPads()
    {
        _rescanPending = false;
        _openFailedAt = null;
        using var ids = SDL_GetGamepads();
        if (ids is null)
            return;

        foreach (var id in ids)
        {
            if (Find(id) != null)
                continue;

            var gamepad = SDL_OpenGamepad(id);
            if (gamepad == null)
            {
                // Retried on a timer, since no further event may come for a pad that's already there.
                _openFailedAt = _clock.GetTimestamp();
                continue;
            }

            _pads.Add(new SdlPad(gamepad, id, ++_lastSerial, _clock));
        }
    }

    private SdlPad? Find(SDL_JoystickID id)
    {
        foreach (var pad in _pads)
        {
            if (pad.Id == id)
                return pad;
        }

        return null;
    }

    // SDL drops events when its queue is full, and a lost removal must not leave a dead pad in charge.
    private void CloseDisconnected()
    {
        for (int i = _pads.Count - 1; i >= 0; i--)
        {
            if (!_pads[i].IsConnected)
                Close(_pads[i]);
        }
    }

    private void Close(SdlPad pad)
    {
        _pads.Remove(pad);
        if (_active == pad)
            _active = null;
        pad.Dispose();
    }

    public void Dispose()
    {
        while (_pads.Count > 0)
            Close(_pads[^1]);
        if (_initialized)
            SDL_Quit(); // This reader is the process's only SDL user, one at a time.
    }
}
