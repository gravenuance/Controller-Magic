using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ControllerMagic;

// The HidHide driver's control device: its two lists and the cloak switch. The driver lets one
// program hold it at a time, so open it for a single read or change and dispose it right away.
internal sealed class HidHideControlDevice : IDisposable
{
    // The interface the driver registers while it is installed and running.
    private static readonly Guid InterfaceClass = new("0C320FF7-BD9B-42B6-BDAF-49FEB9C91649");

    // CTL_CODE(32769, 2048 onwards, METHOD_BUFFERED, FILE_READ_DATA), from HidHide's own sources.
    private const uint GetAllowListCode = 0x80016000;
    private const uint SetAllowListCode = 0x80016004;
    private const uint GetBlockListCode = 0x80016008;
    private const uint SetBlockListCode = 0x8001600C;
    private const uint SetActiveCode = 0x80016014;

    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_ALL = 0x7;
    private const uint OPEN_EXISTING = 3;
    private const int ERROR_FILE_NOT_FOUND = 2;
    private const int ERROR_NOT_FOUND = 1168;

    private readonly SafeFileHandle _device;

    private HidHideControlDevice(SafeFileHandle device) => _device = device;

    public static bool IsInstalled => DeviceTree.PresentInterfaces(InterfaceClass).Count > 0;

    // Null when the driver isn't there; any other failure throws.
    public static HidHideControlDevice? TryOpen()
    {
        var device = CreateFileW(@"\\.\HidHide", GENERIC_READ, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (!device.IsInvalid)
            return new HidHideControlDevice(device);

        int error = Marshal.GetLastPInvokeError();
        device.Dispose();
        return error is ERROR_FILE_NOT_FOUND or ERROR_NOT_FOUND ? null : throw new Win32Exception(error);
    }

    // Programs that still see hidden devices, as NT paths (\Device\HarddiskVolume3\...).
    public IReadOnlyList<string> GetAllowList() => GetList(GetAllowListCode);

    public void SetAllowList(IReadOnlyList<string> imagePaths) => SetList(SetAllowListCode, imagePaths);

    // Device instance IDs that are hidden while the cloak is on.
    public IReadOnlyList<string> GetBlockList() => GetList(GetBlockListCode);

    public void SetBlockList(IReadOnlyList<string> instanceIds) => SetList(SetBlockListCode, instanceIds);

    public void SetActive(bool active) => Control(SetActiveCode, [active ? (byte)1 : (byte)0], null);

    private IReadOnlyList<string> GetList(uint code)
    {
        // An empty output buffer asks for the size.
        var buffer = new byte[Control(code, null, null)];
        int written = Control(code, null, buffer);
        return MultiString.Decode(buffer.AsSpan(0, written));
    }

    private void SetList(uint code, IReadOnlyList<string> entries) => Control(code, MultiString.Encode(entries), null);

    private int Control(uint code, byte[]? input, byte[]? output)
    {
        if (!DeviceIoControl(_device, code, input, input?.Length ?? 0, output, output?.Length ?? 0, out int returned, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        return returned;
    }

    public void Dispose() => _device.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice, uint dwIoControlCode, byte[]? lpInBuffer, int nInBufferSize,
        byte[]? lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, IntPtr lpOverlapped);
}
