using SDL;
using static SDL.SDL3;

namespace ControllerMagic;

// Reads non-Xbox controllers (PS4/PS5, Switch Pro Controller, third-party pads, wired or
// wireless) via SDL3's Gamepad API. Unlike hand-rolled HID usage-page parsing, SDL ships
// a crowd-sourced, per-device-verified mapping database covering thousands of real controllers,
// so SDL_GAMEPAD_BUTTON_SOUTH etc. are already correct for the device's actual layout - no
// guessing axis order or hardcoding vendor-specific button swaps.
//
// SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS is required for a background tray app like this one:
// without it, SDL (like most input APIs) only updates controller state for the focused window.
//
// Not thread-safe by design: construct, use, and dispose this from a single dedicated thread
// (SDL's event queue is meant to be pumped consistently from one thread).
internal sealed unsafe class Sdl3PadReader : IDisposable
{
    private readonly bool _initialized;
    private SDL_Gamepad* _gamepad;
    private SDL_JoystickID _gamepadId;

    // Identifies the currently-open physical controller for HidHide, computed once when opened
    // (not per-tick) since it never changes for the lifetime of one connection. Null whenever no
    // controller is open, or SDL couldn't report a path for this specific device.
    public PhysicalDeviceIdentity? CurrentDeviceIdentity { get; private set; }

    // Bumped on every successful open, so callers can tell a reconnect apart from the same session.
    public int ConnectionSerial { get; private set; }

    // Null when SDL gives no address (e.g. a pad that doesn't report one as its serial).
    public ulong? BluetoothAddress { get; private set; }

    private Color? _appliedLightbar;

    // DS5EffectsState_t from SDL's hidapi PS5 driver: only the player-LED fields are filled in.
    private const int DualSenseEffectSize = 47;
    private const int EnableBits2Offset = 1;
    private const byte EnablePlayerLights = 0x10;
    private const int PlayerLightsOffset = 43;
    private const byte PlayerLightsInstant = 0x20;

    private readonly TimeProvider _clock;
    private bool _isDualSense;
    private readonly PlayerLightsSchedule _playerLights;
    private bool _playerLightsFailureLogged;

    // Long enough to ride out ordinary Bluetooth packet loss without dropping a held drag.
    private static readonly TimeSpan ReportsStaleAfter = TimeSpan.FromMilliseconds(200);

    private readonly ReportWatchdog _watchdog;
    private bool _hasReportStamp;
    private ulong? _lastReportStamp;
    private bool _reportsStopped;
    private int _dropoutCount;

    private FaceButtonMap _faceButtons = FaceButtonMap.Xbox;

    public Sdl3PadReader(TimeProvider clock)
    {
        _clock = clock;
        _watchdog = new ReportWatchdog(clock, ReportsStaleAfter);
        _playerLights = new PlayerLightsSchedule(clock);

        SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");

        // SDL2's RAWINPUT driver leaked Windows USER objects (to the ~10,000-per-process ceiling,
        // breaking the tray menu and every dialog) by activating Windows.Gaming.Input for every
        // connected pad. This SDL3 has no Windows.Gaming.Input or Raw Input joystick code, so only
        // its remaining Windows backends can matter: GameInput is off, which leaves XInput
        // (placeholder paths, skipped below), DirectInput, and HIDAPI for PlayStation and Nintendo pads.
        SDL_SetHint(SDL_HINT_JOYSTICK_GAMEINPUT, "0");

        // Xbox pads stay on XInput, where XInputPadReader owns them, instead of SDL's HIDAPI Xbox
        // drivers, which would give them a real path and get them opened here too.
        SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_XBOX, "0");
        SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_GIP, "0");

        // Over Bluetooth a DualSense starts in simple reports, which carry no touchpad data and
        // ignore lightbar changes; this switches it to enhanced reports until it reconnects.
        SDL_SetHint(SDL_HINT_JOYSTICK_ENHANCED_REPORTS, "1");

        // The player LEDs show battery instead of SDL's player-number pattern.
        SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI_PS5_PLAYER_LED, "0");

        _initialized = SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD);
        if (!_initialized)
        {
            AppLog.Default.Error($"Sdl3PadReader: SDL_Init failed, so only Xbox (XInput) controllers will work: {SDL_GetError()}");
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

    public bool TryGetLatest(out PadState state)
    {
        state = default;
        if (!_initialized)
            return false;

        if (_gamepad == null || !SDL_GamepadConnected(_gamepad))
        {
            CloseController();
            return false;
        }

        var read = Read(_gamepad, _faceButtons);
        bool stale = _watchdog.IsStale(_hasReportStamp ? _lastReportStamp : null, inputChanged: !HasSameInput(read, _lastRead));
        _lastRead = read;
        if (_watchdog.IgnoresStamps && _hasReportStamp)
        {
            _hasReportStamp = false;
            AppLog.Default.Warning("Sdl3PadReader: input is arriving without report stamps; range guard off for this connection");
        }

        state = TrackReportsStopped(stale) ? new PadState { IsConnected = true } : read;
        return true;
    }

    // SDL holds a pad's last state between reports, so input that changes proves reports are arriving.
    private PadState _lastRead;

    internal static bool HasSameInput(PadState a, PadState b) =>
        a.Buttons == b.Buttons
        && a.LeftThumbX == b.LeftThumbX && a.LeftThumbY == b.LeftThumbY
        && a.RightThumbX == b.RightThumbX && a.RightThumbY == b.RightThumbY
        && a.LeftTrigger == b.LeftTrigger && a.RightTrigger == b.RightTrigger
        && a.TouchActive == b.TouchActive && a.TouchX == b.TouchX && a.TouchY == b.TouchY;

    // While true, TryGetLatest hands out a neutral pad that stands in for missing reports.
    public bool ReportsStopped => _reportsStopped;

    // A pad at the edge of range can drop out many times a minute, so only the first is logged in full.
    private bool TrackReportsStopped(bool stopped)
    {
        if (stopped == _reportsStopped)
            return stopped;

        _reportsStopped = stopped;
        if (stopped && _dropoutCount++ == 0)
            AppLog.Default.Warning($"Sdl3PadReader: no reports for {ReportsStaleAfter.TotalMilliseconds:0}ms (out of range?), holding the pad neutral");
        return stopped;
    }

    // Public so the poll loop runs it on every full tick, before the reads. Draining the event
    // queue alone isn't enough: TryOpenFirstAvailable() also
    // has to run when a controller arrives while none is open, or a second, non-XInput controller
    // plugged in beside an XInput one would never be opened.
    public void PumpEvents()
    {
        if (!_initialized)
            return;

        SDL_Event e;
        while (SDL_PollEvent(&e))
        {
            switch ((SDL_EventType)e.type)
            {
                case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED when _gamepad != null && e.gdevice.which == _gamepadId:
                    CloseController();
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED or SDL_EventType.SDL_EVENT_JOYSTICK_ADDED:
                    _rescanPending = true;
                    break;
                case SDL_EventType.SDL_EVENT_GAMEPAD_SENSOR_UPDATE
                    when _gamepad != null && e.gsensor.which == _gamepadId && e.gsensor.sensor == (int)SDL_SensorType.SDL_SENSOR_ACCEL:
                    _lastReportStamp = e.gsensor.sensor_timestamp;
                    break;
            }
        }

        if (_gamepad == null && (_rescanPending || RetryOpenDue()))
            TryOpenFirstAvailable();
    }

    // Enumerating gamepads every tick while nothing is open costs several native calls and a path
    // string per device; SDL reports arrivals (including those present at init) as events instead.
    private bool _rescanPending = true;
    private long? _openFailedAt;
    private static readonly TimeSpan RetryOpenAfter = TimeSpan.FromSeconds(1);

    private bool RetryOpenDue() => _openFailedAt is { } failedAt && _clock.GetElapsedTime(failedAt) >= RetryOpenAfter;

    // Sent only when the colour changes; a pad without a lightbar is simply skipped.
    // Something else sets the lightbar for a while (a fullscreen game); SetLightbar sends again after.
    public void ReleaseLightbar() => _appliedLightbar = null;

    public void SetLightbar(Color color)
    {
        if (_gamepad == null || _appliedLightbar == color)
            return;

        _appliedLightbar = color;
        if (!SDL_GetBooleanProperty(SDL_GetGamepadProperties(_gamepad), SDL_PROP_GAMEPAD_CAP_RGB_LED_BOOLEAN, false))
            return;

        if (!SDL_SetGamepadLED(_gamepad, color.R, color.G, color.B))
            AppLog.Default.Warning($"Sdl3PadReader: failed to set the lightbar: {SDL_GetError()}");
    }

    public BatteryLevel Battery
    {
        get
        {
            if (_gamepad == null)
                return BatteryLevel.Unknown;

            int percent;
            var state = SDL_GetGamepadPowerInfo(_gamepad, &percent);
            return ToBatteryLevel(state, percent);
        }
    }

    // SDL2 reported coarse levels with these cut-offs; a pad on a cable or charging is never "low".
    internal static BatteryLevel ToBatteryLevel(SDL_PowerState state, int percent) => state switch
    {
        SDL_PowerState.SDL_POWERSTATE_NO_BATTERY or SDL_PowerState.SDL_POWERSTATE_CHARGING or SDL_PowerState.SDL_POWERSTATE_CHARGED => BatteryLevel.Wired,
        SDL_PowerState.SDL_POWERSTATE_ON_BATTERY when percent < 0 => BatteryLevel.Unknown,
        SDL_PowerState.SDL_POWERSTATE_ON_BATTERY when percent <= 5 => BatteryLevel.Empty,
        SDL_PowerState.SDL_POWERSTATE_ON_BATTERY when percent <= 20 => BatteryLevel.Low,
        SDL_PowerState.SDL_POWERSTATE_ON_BATTERY when percent <= 70 => BatteryLevel.Medium,
        SDL_PowerState.SDL_POWERSTATE_ON_BATTERY => BatteryLevel.Full,
        _ => BatteryLevel.Unknown,
    };

    // Cheap to call every tick: PlayerLightsSchedule decides when a write actually goes out.
    public void SetPlayerLights(byte mask)
    {
        if (!_isDualSense)
            return;

        var send = _playerLights.Decide(mask);
        if (send == PlayerLightsSend.None)
            return;

        byte* effect = stackalloc byte[DualSenseEffectSize];
        new Span<byte>(effect, DualSenseEffectSize).Clear();
        effect[EnableBits2Offset] = EnablePlayerLights;
        effect[PlayerLightsOffset] = (byte)(mask | PlayerLightsInstant);

        bool sent = SDL_SendGamepadEffect(_gamepad, (IntPtr)effect, DualSenseEffectSize);
        if (send == PlayerLightsSend.Changed)
            AppLog.Default.Info($"Sdl3PadReader: player LEDs 0x{mask:X2} (SendEffect -> {(sent ? "ok" : "failed")})");

        if (!sent && !_playerLightsFailureLogged)
        {
            _playerLightsFailureLogged = true;
            AppLog.Default.Warning($"Sdl3PadReader: failed to set the player LEDs: {SDL_GetError()}");
        }
    }

    private void TryOpenFirstAvailable()
    {
        _rescanPending = false;
        _openFailedAt = null;
        using var ids = SDL_GetGamepads();
        if (ids is null)
            return;

        foreach (var id in ids)
        {
            if (IsXInputBacked(id))
                continue;

            var handle = SDL_OpenGamepad(id);
            if (handle == null)
            {
                // Retried on a timer, since no further event may come for a pad that's already there.
                _openFailedAt ??= _clock.GetTimestamp();
                continue;
            }

            _openFailedAt = null;
            _gamepad = handle;
            _gamepadId = id;
            CurrentDeviceIdentity = TryGetDeviceIdentity(handle);
            BluetoothAddress = IdlePowerOff.ParseBluetoothAddress(SDL_GetGamepadSerial(handle));
            var type = SDL_GetGamepadType(handle);
            _isDualSense = type == SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5;
            _faceButtons = FaceButtonsFor(SDL_GetGamepadButtonLabel(handle, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH));
            _playerLights.Restart();
            _hasReportStamp = ReportStampIsFree(type) && TryEnableReportStamp(handle);
            AppLog.Default.Info($"Sdl3PadReader: opened {type} ({SDL_GetGamepadName(handle)}), range guard {DescribeRangeGuard(type, _hasReportStamp)}, idle power-off {(BluetoothAddress is null ? "unavailable (no address)" : "available")}");
            ConnectionSerial++;
            return;
        }
    }

    // PlayStation pads send IMU data in every report anyway; on a Switch pad SDL powers the IMU and
    // switches it to continuous 60 Hz reports, draining its battery just for this stamp.
    internal static bool ReportStampIsFree(SDL_GamepadType type) =>
        type is SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5;

    private static string DescribeRangeGuard(SDL_GamepadType type, bool hasReportStamp)
    {
        if (hasReportStamp)
            return "on";
        return ReportStampIsFree(type)
            ? "unavailable (no accelerometer stamp)"
            : "unavailable (its report stamp is only free on PlayStation pads)";
    }

    private static bool TryEnableReportStamp(SDL_Gamepad* gamepad) =>
        SDL_GamepadHasSensor(gamepad, SDL_SensorType.SDL_SENSOR_ACCEL)
        && SDL_SetGamepadSensorEnabled(gamepad, SDL_SensorType.SDL_SENSOR_ACCEL, true);

    // XInputPadReader owns XInput pads; opening one here too would read it twice and keep the
    // slot from a returning Bluetooth DualSense.
    private static bool IsXInputBacked(SDL_JoystickID id) =>
        PhysicalDeviceIdentity.IsXInputPlaceholderPath(SDL_GetGamepadPathForID(id));

    // A null path (the device has none to report) must be treated by callers as "can't be hidden"
    // rather than guessing at an identity.
    private static PhysicalDeviceIdentity? TryGetDeviceIdentity(SDL_Gamepad* gamepad)
    {
        string? path = SDL_GetGamepadPath(gamepad);
        if (string.IsNullOrEmpty(path))
            return null;

        return new PhysicalDeviceIdentity(path, SDL_GetGamepadVendor(gamepad), SDL_GetGamepadProduct(gamepad));
    }

    private void CloseController()
    {
        if (_gamepad != null)
        {
            SDL_CloseGamepad(_gamepad);
            // Another pad may already be attached, and it won't announce itself again.
            _rescanPending = true;
        }

        _gamepad = null;
        _gamepadId = 0;
        CurrentDeviceIdentity = null;
        BluetoothAddress = null;
        _appliedLightbar = null;
        _isDualSense = false;
        _faceButtons = FaceButtonMap.Xbox;
        _playerLightsFailureLogged = false;
        if (_dropoutCount > 0)
            AppLog.Default.Info($"Sdl3PadReader: {_dropoutCount} report dropout(s) during this connection");

        _hasReportStamp = false;
        _lastReportStamp = null;
        _lastRead = default;
        _watchdog.Reset();
        _reportsStopped = false;
        _dropoutCount = 0;
    }

    // The app goes by printed labels (as SDL2 did by default); SDL3 reports positions.
    internal readonly record struct FaceButtonMap(PadButtons South, PadButtons East, PadButtons West, PadButtons North)
    {
        public static readonly FaceButtonMap Xbox = new(PadButtons.A, PadButtons.B, PadButtons.X, PadButtons.Y);
    }

    // A Nintendo pad's A/B and X/Y sit where Xbox's B/A and Y/X do.
    internal static FaceButtonMap FaceButtonsFor(SDL_GamepadButtonLabel southLabel) =>
        southLabel == SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_B
            ? new(PadButtons.B, PadButtons.A, PadButtons.Y, PadButtons.X)
            : FaceButtonMap.Xbox;

    private static PadState Read(SDL_Gamepad* gamepad, FaceButtonMap faceButtons)
    {
        var (south, east, west, north) = faceButtons;

        PadButtons buttons = PadButtons.None;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH)) buttons |= south;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST)) buttons |= east;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST)) buttons |= west;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH)) buttons |= north;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER)) buttons |= PadButtons.LeftShoulder;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER)) buttons |= PadButtons.RightShoulder;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK)) buttons |= PadButtons.Back;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START)) buttons |= PadButtons.Start;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK)) buttons |= PadButtons.LeftThumb;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK)) buttons |= PadButtons.RightThumb;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP)) buttons |= PadButtons.DPadUp;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN)) buttons |= PadButtons.DPadDown;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT)) buttons |= PadButtons.DPadLeft;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT)) buttons |= PadButtons.DPadRight;
        if (IsDown(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_TOUCHPAD)) buttons |= PadButtons.TouchpadClick;

        // SDL's Y axes increase downward (like raw HID); invert so positive means "up",
        // matching the convention the rest of this app expects.
        short leftX = SDL_GetGamepadAxis(gamepad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX);
        short leftY = InvertAxis(SDL_GetGamepadAxis(gamepad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY));
        short rightX = SDL_GetGamepadAxis(gamepad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX);
        short rightY = InvertAxis(SDL_GetGamepadAxis(gamepad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY));

        byte leftTrigger = TriggerToByte(SDL_GetGamepadAxis(gamepad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER));
        byte rightTrigger = TriggerToByte(SDL_GetGamepadAxis(gamepad, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER));

        bool touchActive = TryReadFirstFinger(gamepad, out float touchX, out float touchY);

        return new PadState
        {
            IsConnected = true,
            LeftThumbX = leftX,
            LeftThumbY = leftY,
            RightThumbX = rightX,
            RightThumbY = rightY,
            LeftTrigger = leftTrigger,
            RightTrigger = rightTrigger,
            Buttons = buttons,
            TouchActive = touchActive,
            TouchX = touchX,
            TouchY = touchY
        };
    }

    private static bool TryReadFirstFinger(SDL_Gamepad* gamepad, out float x, out float y)
    {
        x = 0;
        y = 0;
        if (SDL_GetNumGamepadTouchpads(gamepad) == 0)
            return false;

        SDLBool down;
        float fingerX, fingerY;
        bool ok = SDL_GetGamepadTouchpadFinger(gamepad, 0, 0, &down, &fingerX, &fingerY, null);
        x = fingerX;
        y = fingerY;
        return ok && down;
    }

    private static bool IsDown(SDL_Gamepad* gamepad, SDL_GamepadButton button) =>
        SDL_GetGamepadButton(gamepad, button);

    private static short InvertAxis(short value) =>
        value == short.MinValue ? short.MaxValue : (short)-value;

    private static byte TriggerToByte(short value)
    {
        if (value < 0) value = 0;
        return (byte)(value >> 7); // SDL trigger range 0..32767 -> 0..255
    }

    public void Dispose()
    {
        CloseController();
        if (_initialized)
            SDL_Quit(); // This reader is the process's only SDL user, one at a time.
    }
}
