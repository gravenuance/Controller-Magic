using SDL;
using static SDL.SDL3;

namespace ControllerMagic;

// One open of a pad. Serial tells a reconnect apart from the same session; Identity is null when SDL
// reports no path, which callers must treat as "can't be hidden" rather than guess.
internal sealed record PadConnection(string Name, PhysicalDeviceIdentity? Identity, int Serial);

// One pad Sdl3PadReader holds open, with the state that lasts as long as its connection. Same single
// thread as the reader.
internal sealed unsafe class SdlPad : IDisposable
{
    // DS5EffectsState_t from SDL's hidapi PS5 driver: only the player-LED fields are filled in.
    private const int DualSenseEffectSize = 47;
    private const int EnableBits2Offset = 1;
    private const byte EnablePlayerLights = 0x10;
    private const int PlayerLightsOffset = 43;
    private const byte PlayerLightsInstant = 0x20;

    // Long enough to ride out ordinary Bluetooth packet loss without dropping a held drag.
    private static readonly TimeSpan ReportsStaleAfter = TimeSpan.FromMilliseconds(200);

    private readonly SDL_Gamepad* _gamepad;
    private readonly bool _isDualSense;
    private readonly FaceButtonMap _faceButtons;

    private readonly PlayerLightsSchedule _playerLights;
    private bool _playerLightsFailureLogged;
    private Color? _appliedLightbar;
    private Color? _lastSentLightbar; // survives ReleaseLightbar

    private readonly ReportWatchdog _watchdog;
    private bool _hasReportStamp;
    private ulong? _lastReportStamp;
    private int _dropoutCount;

    // SDL holds a pad's last state between reports, so input that changes proves reports are arriving.
    private PadState _lastRead;

    // Takes over an open gamepad and closes it on Dispose.
    public SdlPad(SDL_Gamepad* gamepad, SDL_JoystickID id, int serial, TimeProvider clock)
    {
        _gamepad = gamepad;
        Id = id;
        Connection = new PadConnection(SDL_GetGamepadName(gamepad) ?? "unnamed", TryGetDeviceIdentity(gamepad), serial);
        BluetoothAddress = FindBluetoothAddress(SDL_GetGamepadSerial(gamepad), Connection.Identity?.InterfacePath, LinuxInputDevice.ClassFolder);

        var type = SDL_GetGamepadType(gamepad);
        _isDualSense = type == SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5;
        _faceButtons = FaceButtonsFor(SDL_GetGamepadButtonLabel(gamepad, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH));
        _playerLights = new PlayerLightsSchedule(clock);
        _watchdog = new ReportWatchdog(clock, ReportsStaleAfter);
        _hasReportStamp = ReportStampIsFree(type) && TryEnableReportStamp(gamepad);
        AppLog.Default.Info($"SdlPad: opened {type} ({Connection.Name}), range guard {DescribeRangeGuard(type, _hasReportStamp)}, idle power-off {(BluetoothAddress is null ? "unavailable (no address)" : "available")}");
    }

    public SDL_JoystickID Id { get; }

    public PadConnection Connection { get; }

    // Null for a pad that doesn't report one.
    public ulong? BluetoothAddress { get; }

    public bool HasOwnPath =>
        Connection.Identity is { } identity && !PhysicalDeviceIdentity.IsXInputPlaceholderPath(identity.InterfacePath);

    public bool IsConnected => SDL_GamepadConnected(_gamepad);

    // The last Update's state.
    public PadState State { get; private set; }

    // While true, State is a neutral pad that stands in for missing reports.
    public bool ReportsStopped { get; private set; }

    public void OnReportStamp(ulong stamp) => _lastReportStamp = stamp;

    public void Update()
    {
        var read = Read(_gamepad, _faceButtons);
        bool stale = _watchdog.IsStale(_hasReportStamp ? _lastReportStamp : null, inputChanged: !HasSameInput(read, _lastRead));
        _lastRead = read;
        if (_watchdog.IgnoresStamps && _hasReportStamp)
        {
            _hasReportStamp = false;
            AppLog.Default.Warning("SdlPad: input is arriving without report stamps; range guard off for this connection");
        }

        TrackReportsStopped(stale);
        State = stale ? new PadState { IsConnected = true } : read;
    }

    internal static bool HasSameInput(PadState a, PadState b) =>
        a.Buttons == b.Buttons
        && a.LeftThumbX == b.LeftThumbX && a.LeftThumbY == b.LeftThumbY
        && a.RightThumbX == b.RightThumbX && a.RightThumbY == b.RightThumbY
        && a.LeftTrigger == b.LeftTrigger && a.RightTrigger == b.RightTrigger
        && a.TouchActive == b.TouchActive && a.TouchX == b.TouchX && a.TouchY == b.TouchY
        && a.Touch2Active == b.Touch2Active && a.Touch2X == b.Touch2X && a.Touch2Y == b.Touch2Y;

    // A pad at the edge of range can drop out many times a minute, so only the first is logged in full.
    private void TrackReportsStopped(bool stopped)
    {
        if (stopped == ReportsStopped)
            return;

        ReportsStopped = stopped;
        if (stopped && _dropoutCount++ == 0)
            AppLog.Default.Warning($"SdlPad: no reports for {ReportsStaleAfter.TotalMilliseconds:0}ms (out of range?), holding the pad neutral");
    }

    // Something else sets the lightbar for a while (a fullscreen game); SetLightbar sends again after.
    public void ReleaseLightbar() => _appliedLightbar = null;

    // Sent only when the colour changes; a pad without a lightbar is simply skipped.
    public void SetLightbar(Color color)
    {
        if (_appliedLightbar == color)
            return;

        _appliedLightbar = color;
        if (!SDL_GetBooleanProperty(SDL_GetGamepadProperties(_gamepad), SDL_PROP_GAMEPAD_CAP_RGB_LED_BOOLEAN, false))
            return;

        // SDL drops a colour equal to its last one for 5 s, though a game may have changed the pad since;
        // a shade one step off gets the real one through.
        if (_lastSentLightbar == color)
            SDL_SetGamepadLED(_gamepad, color.R, color.G, (byte)(color.B ^ 1));

        _lastSentLightbar = color;
        if (!SDL_SetGamepadLED(_gamepad, color.R, color.G, color.B))
            AppLog.Default.Warning($"SdlPad: failed to set the lightbar: {SDL_GetError()}");
    }

    public BatteryLevel Battery
    {
        get
        {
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
            AppLog.Default.Info($"SdlPad: player LEDs 0x{mask:X2} (SendEffect -> {(sent ? "ok" : "failed")})");

        if (!sent && !_playerLightsFailureLogged)
        {
            _playerLightsFailureLogged = true;
            AppLog.Default.Warning($"SdlPad: failed to set the player LEDs: {SDL_GetError()}");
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

    internal static ulong? FindBluetoothAddress(string? serial, string? devicePath, string classFolder) =>
        IdlePowerOff.ParseBluetoothAddress(serial)
            ?? IdlePowerOff.ParseBluetoothAddress(LinuxInputDevice.UniqueId(devicePath, classFolder));

    private static PhysicalDeviceIdentity? TryGetDeviceIdentity(SDL_Gamepad* gamepad)
    {
        string? path = SDL_GetGamepadPath(gamepad);
        return string.IsNullOrEmpty(path)
            ? null
            : new PhysicalDeviceIdentity(path, SDL_GetGamepadVendor(gamepad), SDL_GetGamepadProduct(gamepad));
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

        bool touchActive = false;
        float touchX = 0, touchY = 0;
        bool touch2Active = false;
        float touch2X = 0, touch2Y = 0;

        if (SDL_GetNumGamepadTouchpads(gamepad) > 0)
        {
            int fingers = SDL_GetNumGamepadTouchpadFingers(gamepad, 0);
            if (fingers > 0)
                touchActive = TryReadFinger(gamepad, 0, out touchX, out touchY);
            if (fingers > 1)
                touch2Active = TryReadFinger(gamepad, 1, out touch2X, out touch2Y);
        }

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
            TouchY = touchY,
            Touch2Active = touch2Active,
            Touch2X = touch2X,
            Touch2Y = touch2Y
        };
    }

    private static bool TryReadFinger(SDL_Gamepad* gamepad, int finger, out float x, out float y)
    {
        SDLBool down;
        float fingerX, fingerY;
        if (SDL_GetGamepadTouchpadFinger(gamepad, 0, finger, &down, &fingerX, &fingerY, null) && down)
        {
            x = fingerX;
            y = fingerY;
            return true;
        }

        x = 0;
        y = 0;
        return false;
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
        SDL_CloseGamepad(_gamepad);
        if (_dropoutCount > 0)
            AppLog.Default.Info($"SdlPad: {_dropoutCount} report dropout(s) during this connection");
    }
}
