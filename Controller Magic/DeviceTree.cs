using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ControllerMagic;

// Lookups in Windows' device tree (CfgMgr32).
internal static class DeviceTree
{
    private const int CR_SUCCESS = 0;
    private const int CR_BUFFER_SMALL = 26;
    private const int CR_NO_SUCH_DEVICE_INTERFACE = 55;
    private const uint CM_GET_DEVICE_INTERFACE_LIST_PRESENT = 0;
    private const uint CM_LOCATE_DEVNODE_NORMAL = 0;
    private const int MAX_DEVICE_ID_LEN = 200;

    private const string TreeRootId = @"HTREE\ROOT\0";

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    // The paths of every present device interface of a class.
    public static IReadOnlyList<string> PresentInterfaces(Guid interfaceClass)
    {
        while (true)
        {
            ThrowOnFailure(CM_Get_Device_Interface_List_SizeW(out uint length, ref interfaceClass, null, CM_GET_DEVICE_INTERFACE_LIST_PRESENT));
            var buffer = new char[length];
            int result = CM_Get_Device_Interface_ListW(ref interfaceClass, null, buffer, length, CM_GET_DEVICE_INTERFACE_LIST_PRESENT);
            if (result == CR_BUFFER_SMALL)
                continue; // A device arrived between the two calls.

            ThrowOnFailure(result);
            return MultiString.Decode(buffer);
        }
    }

    // The instance ID of the device behind an interface path; null when Windows doesn't know the path.
    public static string? InstanceIdOf(string interfacePath)
    {
        // DEVPKEY_Device_InstanceId
        var key = new DEVPROPKEY { fmtid = new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), pid = 256 };
        var buffer = new char[MAX_DEVICE_ID_LEN + 1];
        uint size = (uint)(buffer.Length * sizeof(char));
        int result = CM_Get_Device_Interface_PropertyW(interfacePath, ref key, out _, buffer, ref size, 0);
        if (result == CR_NO_SUCH_DEVICE_INTERFACE)
            return null;

        ThrowOnFailure(result);
        return UpToNull(buffer);
    }

    // Whether the device hangs under a software bus such as ViGEmBus instead of real hardware.
    public static bool IsVirtual(string instanceId) => IsSoftwareBus(TopmostAncestorOf(instanceId));

    // Virtual pad buses are root-enumerated as system devices or USB controllers. Other
    // root-enumerated parents aren't pads' and count as real.
    internal static bool IsSoftwareBus(string topmostInstanceId) =>
        topmostInstanceId.StartsWith(@"ROOT\SYSTEM", StringComparison.OrdinalIgnoreCase)
        || topmostInstanceId.StartsWith(@"ROOT\USB", StringComparison.OrdinalIgnoreCase);

    // The device right below the root of the tree; the device itself when its parents can't be read.
    private static string TopmostAncestorOf(string instanceId)
    {
        string topmost = instanceId;
        if (CM_Locate_DevNodeW(out uint node, instanceId, CM_LOCATE_DEVNODE_NORMAL) != CR_SUCCESS)
            return topmost;

        var buffer = new char[MAX_DEVICE_ID_LEN + 1];
        while (CM_Get_Parent(out uint parent, node, 0) == CR_SUCCESS
            && CM_Get_Device_IDW(parent, buffer, (uint)buffer.Length, 0) == CR_SUCCESS)
        {
            string parentId = UpToNull(buffer);
            if (parentId.Equals(TreeRootId, StringComparison.OrdinalIgnoreCase))
                break;

            topmost = parentId;
            node = parent;
        }

        return topmost;
    }

    private static string UpToNull(char[] buffer)
    {
        int end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end < 0 ? buffer.Length : end);
    }

    private static void ThrowOnFailure(int configManagerResult)
    {
        if (configManagerResult != CR_SUCCESS)
            throw new Win32Exception($"Configuration Manager error {configManagerResult}");
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_Interface_List_SizeW(
        out uint pulLen, ref Guid InterfaceClassGuid, string? pDeviceID, uint ulFlags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_Interface_ListW(
        ref Guid InterfaceClassGuid, string? pDeviceID, [Out] char[] Buffer, uint BufferLen, uint ulFlags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_Interface_PropertyW(
        string pszDeviceInterface, ref DEVPROPKEY PropertyKey, out uint PropertyType,
        [Out] char[] PropertyBuffer, ref uint PropertyBufferSize, uint ulFlags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern int CM_Get_Parent(out uint pdnDevInst, uint dnDevInst, uint ulFlags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_IDW(uint dnDevInst, [Out] char[] Buffer, uint BufferLen, uint ulFlags);
}
