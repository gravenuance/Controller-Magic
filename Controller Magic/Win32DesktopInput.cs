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

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, ref INPUT pInputs, int cbSize);

    // Returns how many events were inserted, as SendInput does.
    internal delegate uint NativeSend(ReadOnlySpan<INPUT> inputs);

    private readonly NativeSend _send;
    private readonly ICursor _cursor;

    public Win32DesktopInput()
        : this(static inputs => SendInput((uint)inputs.Length, ref MemoryMarshal.GetReference(inputs), InputSize), new Win32Cursor())
    {
    }

    internal Win32DesktopInput(NativeSend send, ICursor cursor)
    {
        _send = send;
        _cursor = cursor;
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

    // The cursor is placed rather than moved: relative moves go through Windows' "Enhance pointer
    // precision" acceleration on top of the stick's own curve, and absolute input lands 1 px short
    // most of the time, where the next move would start. Placing it isn't input, so the display is
    // kept awake separately.
    public void MoveCursor(int dx, int dy)
    {
        var screen = _cursor.VirtualScreen;
        if (screen.Width <= 0 || screen.Height <= 0)
            return;

        var position = _cursor.Position;
        _cursor.Place(new Point(
            Math.Clamp(position.X + dx, screen.Left, screen.Right - 1),
            Math.Clamp(position.Y + dy, screen.Top, screen.Bottom - 1)));
        _cursor.KeepDisplayAwake();
    }
}
