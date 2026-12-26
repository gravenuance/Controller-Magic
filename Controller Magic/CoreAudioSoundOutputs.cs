using System.Runtime.InteropServices;
using static ControllerMagic.CoreAudioInterop;

namespace ControllerMagic;

// Core Audio lists the devices; setting the default goes through IPolicyConfig, which Windows' own
// Sound settings use. It is undocumented but unchanged since Windows 7.
internal sealed class CoreAudioSoundOutputs : ISoundOutputs
{
    private const int STGM_READ = 0;
    private const ushort VT_LPWSTR = 31;

    private static readonly PROPERTYKEY FriendlyNameKey = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

    [ComImport]
    [Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient;

    // Only SetDefaultEndpoint is called; the slots before it keep the vtable in order.
    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();

        void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT value);

    public IReadOnlyList<SoundOutput> Active()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        var devices = enumerator.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE);
        int count = devices.GetCount();
        var outputs = new List<SoundOutput>(count);
        for (int i = 0; i < count; i++)
        {
            var device = devices.Item(i);
            string id = device.GetId();
            outputs.Add(new SoundOutput(id, FriendlyName(device) ?? id));
        }

        return outputs;
    }

    public string? DefaultId() => DefaultRenderDevice()?.GetId();

    // Every role, as picking a device in Windows' sound settings does, so calls follow too.
    public void SetDefault(string id)
    {
        var policy = (IPolicyConfig)new PolicyConfigClient();
        policy.SetDefaultEndpoint(id, ERole.Console);
        policy.SetDefaultEndpoint(id, ERole.Multimedia);
        policy.SetDefaultEndpoint(id, ERole.Communications);
    }

    private static string? FriendlyName(IMMDevice device)
    {
        var store = device.OpenPropertyStore(STGM_READ);
        store.GetValue(FriendlyNameKey, out var value);
        try
        {
            return value.vt == VT_LPWSTR ? Marshal.PtrToStringUni(value.pointer) : null;
        }
        finally
        {
            _ = PropVariantClear(ref value);
        }
    }
}
