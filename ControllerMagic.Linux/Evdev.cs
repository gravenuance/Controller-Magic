using System.Runtime.InteropServices;

namespace ControllerMagic;

// The kernel's struct input_event on 64-bit Linux.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct EvdevEvent(long Seconds, long Microseconds, ushort Type, ushort Code, int Value)
{
    // The kernel fills in the time.
    public EvdevEvent(ushort type, ushort code, int value)
        : this(0, 0, type, code, value)
    {
    }
}

// Numbers from linux/input-event-codes.h.
internal static class Evdev
{
    public const ushort TypeSync = 0;
    public const ushort TypeKey = 1;
    public const ushort TypeRelative = 2;

    public const ushort RelativeX = 0x00;
    public const ushort RelativeY = 0x01;
    public const ushort RelativeHorizontalWheel = 0x06;
    public const ushort RelativeWheel = 0x08;
    // In 1/120 of a notch; the two above count whole notches, for programs that don't read these.
    public const ushort RelativeWheelHighRes = 0x0B;
    public const ushort RelativeHorizontalWheelHighRes = 0x0C;

    public const ushort ButtonLeft = 0x110;
    public const ushort ButtonRight = 0x111;

    public const ushort KeyTab = 15;

    // Ends a group of events that happened together.
    public static readonly EvdevEvent Sync = new(TypeSync, 0, 0);

    // Both sides name a key by its place on a US keyboard, so the user's layout applies to it here too.
    public static ushort KeyCode(VirtualKey key) => key switch
    {
        VirtualKey.Backspace => 14,
        VirtualKey.Enter => 28,
        VirtualKey.Shift => 42,
        VirtualKey.Control => 29,
        VirtualKey.Escape => 1,
        VirtualKey.Space => 57,
        VirtualKey.Left => 105,
        VirtualKey.Up => 103,
        VirtualKey.Right => 106,
        VirtualKey.Down => 108,

        VirtualKey.D1 => 2,
        VirtualKey.D2 => 3,
        VirtualKey.D3 => 4,
        VirtualKey.D4 => 5,
        VirtualKey.D5 => 6,
        VirtualKey.D6 => 7,
        VirtualKey.D7 => 8,
        VirtualKey.D8 => 9,
        VirtualKey.D9 => 10,
        VirtualKey.D0 => 11,

        VirtualKey.Q => 16,
        VirtualKey.W => 17,
        VirtualKey.E => 18,
        VirtualKey.R => 19,
        VirtualKey.T => 20,
        VirtualKey.Y => 21,
        VirtualKey.U => 22,
        VirtualKey.I => 23,
        VirtualKey.O => 24,
        VirtualKey.P => 25,
        VirtualKey.A => 30,
        VirtualKey.S => 31,
        VirtualKey.D => 32,
        VirtualKey.F => 33,
        VirtualKey.G => 34,
        VirtualKey.H => 35,
        VirtualKey.J => 36,
        VirtualKey.K => 37,
        VirtualKey.L => 38,
        VirtualKey.Z => 44,
        VirtualKey.X => 45,
        VirtualKey.C => 46,
        VirtualKey.V => 47,
        VirtualKey.B => 48,
        VirtualKey.N => 49,
        VirtualKey.M => 50,

        VirtualKey.MediaPlayPause => 164,

        VirtualKey.Minus => 12,
        VirtualKey.EqualsSign => 13,
        VirtualKey.LeftBracket => 26,
        VirtualKey.RightBracket => 27,
        VirtualKey.Semicolon => 39,
        VirtualKey.Quote => 40,
        VirtualKey.Backquote => 41,
        VirtualKey.Backslash => 43,
        VirtualKey.Comma => 51,
        VirtualKey.Period => 52,
        VirtualKey.Slash => 53,

        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "No Linux key code"),
    };
}
