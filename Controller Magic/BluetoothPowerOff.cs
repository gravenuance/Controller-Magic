using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ControllerMagic;

// Needs no elevation: a standard user may disconnect a device from the radio it's connected to.
internal sealed class BluetoothPowerOff : IControllerPowerOff
{
    private const uint IOCTL_BTH_DISCONNECT_DEVICE = 0x41000C;

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_FIND_RADIO_PARAMS
    {
        public uint dwSize;
    }

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS pbtfrp, out IntPtr phRadio);

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindNextRadio(IntPtr hFind, out IntPtr phRadio);

    [DllImport("BluetoothApis.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindRadioClose(IntPtr hFind);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice, uint dwIoControlCode, ref ulong lpInBuffer, int nInBufferSize,
        IntPtr lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    // Tries every radio, since the pad is only known to the one it's connected through.
    public bool TryPowerOff(ulong bluetoothAddress)
    {
        var findParams = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_FIND_RADIO_PARAMS>() };
        IntPtr find = BluetoothFindFirstRadio(ref findParams, out IntPtr radio);
        if (find == IntPtr.Zero)
        {
            AppLog.Default.Warning($"IdlePowerOff: no Bluetooth radio to switch the controller off with ({new Win32Exception(Marshal.GetLastPInvokeError()).Message})");
            return false;
        }

        int lastError = 0;
        try
        {
            do
            {
                ulong address = bluetoothAddress;
                bool disconnected = DeviceIoControl(radio, IOCTL_BTH_DISCONNECT_DEVICE, ref address, sizeof(ulong), IntPtr.Zero, 0, out _, IntPtr.Zero);
                if (!disconnected)
                    lastError = Marshal.GetLastPInvokeError();
                CloseHandle(radio);
                if (disconnected)
                    return true;
            }
            while (BluetoothFindNextRadio(find, out radio));
        }
        finally
        {
            BluetoothFindRadioClose(find);
        }

        // A pad on USB has no Bluetooth link to drop; that's expected, not a fault.
        AppLog.Default.Info($"IdlePowerOff: couldn't switch the controller off ({new Win32Exception(lastError).Message}); it may be on USB");
        return false;
    }
}
