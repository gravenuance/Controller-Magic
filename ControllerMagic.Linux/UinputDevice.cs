using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ControllerMagic;

// A mouse and keyboard the kernel makes for us, which the desktop treats like plugged-in ones. One
// device for both, so a click and the modifier held for it arrive in order.
internal sealed class UinputDevice : IDisposable
{
    public const string DevicePath = "/dev/uinput";
    private const string Name = "Controller Magic";

    // From linux/uinput.h.
    private const nuint SetEventType = 0x40045564;
    private const nuint SetKey = 0x40045565;
    private const nuint SetRelativeAxis = 0x40045566;
    private const nuint Setup = 0x405C5503;
    private const nuint Create = 0x5501;
    private const int SetupSize = 92;
    private const int SetupNameOffset = 8;
    private const ushort VirtualBus = 0x06;

    private static readonly ushort[] Axes =
    [
        Evdev.RelativeX, Evdev.RelativeY,
        Evdev.RelativeWheel, Evdev.RelativeHorizontalWheel,
        Evdev.RelativeWheelHighRes, Evdev.RelativeHorizontalWheelHighRes,
    ];

    private readonly SafeFileHandle _handle;

    // Throws IOException or UnauthorizedAccessException when the system doesn't allow it.
    public UinputDevice()
    {
        _handle = File.OpenHandle(DevicePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        try
        {
            Control(SetEventType, Evdev.TypeKey);
            foreach (ushort key in Keys())
                Control(SetKey, key);

            Control(SetEventType, Evdev.TypeRelative);
            foreach (ushort axis in Axes)
                Control(SetRelativeAxis, axis);

            byte[] setup = new byte[SetupSize];
            BinaryPrimitives.WriteUInt16LittleEndian(setup, VirtualBus);
            Encoding.ASCII.GetBytes(Name, setup.AsSpan(SetupNameOffset));
            Check(ioctl(_handle, Setup, setup));
            Control(Create, 0);
        }
        catch
        {
            _handle.Dispose();
            throw;
        }
    }

    // Tab is never pressed, but udev only takes a device for a keyboard when it has every key up to S.
    internal static IEnumerable<ushort> Keys() =>
        Enum.GetValues<VirtualKey>().Where(key => key != VirtualKey.None).Select(Evdev.KeyCode)
            .Concat([Evdev.KeyTab, Evdev.ButtonLeft, Evdev.ButtonRight]);

    [DllImport("libc", SetLastError = true)]
    private static extern int ioctl(SafeFileHandle fd, nuint request, nint value);

    [DllImport("libc", SetLastError = true)]
    private static extern int ioctl(SafeFileHandle fd, nuint request, byte[] value);

    private void Control(nuint request, nint value) => Check(ioctl(_handle, request, value));

    private static void Check(int result)
    {
        if (result < 0)
            throw new IOException($"{DevicePath}: {Marshal.GetLastPInvokeErrorMessage()}");
    }

    // The kernel takes the whole group at once. Throws IOException when it doesn't.
    public void Write(ReadOnlySpan<EvdevEvent> events) =>
        RandomAccess.Write(_handle, MemoryMarshal.AsBytes(events), fileOffset: 0);

    // Closing the handle removes the device, which also releases any key it still holds down.
    public void Dispose() => _handle.Dispose();
}
