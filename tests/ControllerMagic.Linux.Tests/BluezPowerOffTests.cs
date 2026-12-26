using Xunit;

namespace ControllerMagic.Tests;

public class BluezPowerOffTests
{
    private const ulong Pad = 0xAABBCCDDEE0F;
    private const string Other = "/org/bluez/hci0/dev_11_22_33_44_55_66";
    private const string PadOnFirstAdapter = "/org/bluez/hci0/dev_AA_BB_CC_DD_EE_0F";
    private const string PadOnSecondAdapter = "/org/bluez/hci1/dev_AA_BB_CC_DD_EE_0F";

    // As busctl prints it, with fewer objects and properties. The player names its pad once more.
    private const string Objects =
        $$$$"""
        a{oa{sa{sv}}} 7 "/org/bluez" 1 "org.bluez.AgentManager1" 0 "/org/bluez/hci0" 1 "org.bluez.Adapter1" 1 "Address" s "AA:BB:CC:DD:EE:0F" "{{{{Other}}}}" 1 "org.bluez.Device1" 2 "Address" s "11:22:33:44:55:66" "Name" s "Pad \303\251" "{{{{PadOnFirstAdapter}}}}" 1 "org.bluez.Device1" 1 "ManufacturerData" a{qv} 1 76 ay 2 1 2 "{{{{PadOnFirstAdapter}}}}/player0" 1 "org.bluez.MediaPlayer1" 1 "Device" o "{{{{PadOnFirstAdapter}}}}" "{{{{PadOnSecondAdapter}}}}" 1 "org.bluez.Device1" 0 "/org/bluez/hci1" 0
        """;

    private readonly List<string> _calls = [];
    private string[] _connected = [];

    private bool TryPowerOff() => new BluezPowerOff(arguments =>
    {
        _calls.Add(string.Join(' ', arguments));
        return arguments switch
        {
            [_, _, "call", "org.bluez", "/", "org.freedesktop.DBus.ObjectManager", "GetManagedObjects"] => Objects,
            [_, _, "call", "org.bluez", var device, "org.freedesktop.DBus.Properties", "Get", "ss", "org.bluez.Device1", "Connected"] =>
                _connected.Contains(device) ? "v b true\n" : "v b false\n",
            _ => "",
        };
    }).TryPowerOff(Pad);

    [Fact]
    public void ConnectedPad_IsDisconnectedFromTheAdapterItIsOn()
    {
        _connected = [Other, PadOnSecondAdapter];

        Assert.True(TryPowerOff());
        Assert.Equal($"--timeout=4 --auto-start=no call org.bluez {PadOnSecondAdapter} org.bluez.Device1 Disconnect", _calls[^1]);
        // The list, both places the pad is known at, and this one.
        Assert.Equal(4, _calls.Count);
    }

    [Fact]
    public void PadOnUsb_DisconnectsNothing()
    {
        _connected = [Other];

        Assert.False(TryPowerOff());
        Assert.DoesNotContain(_calls, call => call.EndsWith("Disconnect", StringComparison.Ordinal));
    }

    // Where there is no Bluetooth, starting BlueZ would keep the poll thread waiting.
    [Fact]
    public void Bluez_IsNeverStarted()
    {
        _connected = [PadOnFirstAdapter];

        TryPowerOff();

        Assert.All(_calls, call => Assert.Contains("--auto-start=no", call, StringComparison.Ordinal));
    }

    [Fact]
    public void Failure_IsNoPowerOff() =>
        Assert.False(new BluezPowerOff(_ => throw new InvalidOperationException("busctl failed")).TryPowerOff(Pad));
}
