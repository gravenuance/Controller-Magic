using System.Runtime.InteropServices;

namespace ControllerMagic;

[StructLayout(LayoutKind.Sequential)]
internal struct INPUT
{
    public uint type;
    public InputUnion U;
}

[StructLayout(LayoutKind.Explicit)]
internal struct InputUnion
{
    [FieldOffset(0)] public MOUSEINPUT mi;
    [FieldOffset(0)] public KEYBDINPUT ki;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MOUSEINPUT
{
    public int dx;
    public int dy;
    public uint mouseData;
    public uint dwFlags;
    public uint time;
    public IntPtr dwExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct KEYBDINPUT
{
    public ushort wVk;
    public ushort wScan;
    public uint dwFlags;
    public uint time;
    public IntPtr dwExtraInfo;
}

internal sealed class Win32DesktopInput : IDesktopInput
{
    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_HWHEEL = 0x1000;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private static readonly int InputSize = Marshal.SizeOf<INPUT>();

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, ref INPUT pInputs, int cbSize);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    // Returns how many events were inserted, as SendInput does.
    internal delegate uint NativeSend(ReadOnlySpan<INPUT> inputs);

    private readonly NativeSend _send;

    public Win32DesktopInput()
        : this(static inputs => SendInput((uint)inputs.Length, ref MemoryMarshal.GetReference(inputs), InputSize))
    {
    }

    internal Win32DesktopInput(NativeSend send)
    {
        _send = send;
    }

    // The most InputEmulator sends at once.
    private const int StackBatch = 4;

    private bool _sendFailing;

    // Logged once per run of failures: a blocked foreground window rejects every tick's input.
    public bool Send(ReadOnlySpan<InputEvent> inputs)
    {
        if (inputs.IsEmpty)
            return true;

        Span<INPUT> native = inputs.Length <= StackBatch ? stackalloc INPUT[inputs.Length] : new INPUT[inputs.Length];
        for (int i = 0; i < inputs.Length; i++)
            native[i] = ToNative(inputs[i]);

        uint sent = _send(native);
        if (sent == native.Length)
        {
            _sendFailing = false;
            return true;
        }

        if (!_sendFailing)
        {
            AppLog.Default.Warning(
                $"Win32DesktopInput: SendInput inserted {sent} of {native.Length} events (Win32 error {Marshal.GetLastPInvokeError()}); the foreground window may be elevated");
            _sendFailing = true;
        }

        return false;
    }

    internal static INPUT ToNative(InputEvent input) => input.Action switch
    {
        InputAction.KeyDown => Key(input.Key, flags: 0),
        InputAction.KeyUp => Key(input.Key, KEYEVENTF_KEYUP),
        InputAction.LeftDown => Mouse(MOUSEEVENTF_LEFTDOWN),
        InputAction.LeftUp => Mouse(MOUSEEVENTF_LEFTUP),
        InputAction.RightDown => Mouse(MOUSEEVENTF_RIGHTDOWN),
        InputAction.RightUp => Mouse(MOUSEEVENTF_RIGHTUP),
        InputAction.ScrollVertical => Mouse(MOUSEEVENTF_WHEEL, input.Delta),
        InputAction.ScrollHorizontal => Mouse(MOUSEEVENTF_HWHEEL, input.Delta),
        _ => throw new InvalidOperationException($"Unhandled input action {input.Action}"),
    };

    private static INPUT Mouse(uint flags, int wheelDelta = 0)
    {
        var input = new INPUT { type = INPUT_MOUSE };
        input.U.mi.dwFlags = flags;
        input.U.mi.mouseData = unchecked((uint)wheelDelta);
        return input;
    }

    private static INPUT Key(VirtualKey key, uint flags)
    {
        var input = new INPUT { type = INPUT_KEYBOARD };
        input.U.ki.wVk = (ushort)key;
        input.U.ki.dwFlags = flags;
        return input;
    }

    public Point CursorPosition => GetCursorPos(out var point) ? point : Point.Empty;

    // Both gates are for the poll thread, which calls these on every cursor move.
    private static readonly TimeSpan ThrottleInterval = TimeSpan.FromSeconds(1);
    private readonly IntervalGate _screenRefresh = new(TimeProvider.System, ThrottleInterval);
    private readonly IntervalGate _keepAwakeThrottle = new(TimeProvider.System, ThrottleInterval);
    private Rectangle _virtualScreen;

    // Re-read at most once a second: a display change is rare, and a move is made ~125 times a second.
    public Rectangle VirtualScreen
    {
        get
        {
            if (_screenRefresh.TryEnter())
            {
                _virtualScreen = new(
                    GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
                    GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
            }

            return _virtualScreen;
        }
    }

    public void SetCursorPosition(Point position) => SetCursorPos(position.X, position.Y);

    private bool _keepAwakeFailureLogged;

    // Without ES_CONTINUOUS this is a one-off reset, so nothing is left held when moves stop.
    // Once a second is far inside any idle timeout.
    public void KeepDisplayAwake()
    {
        if (!_keepAwakeThrottle.TryEnter())
            return;

        if (SetThreadExecutionState(ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED) != 0 || _keepAwakeFailureLogged)
            return;

        _keepAwakeFailureLogged = true;
        AppLog.Default.Warning("Win32DesktopInput: SetThreadExecutionState failed; the display may dim while the stick moves the cursor");
    }
}
