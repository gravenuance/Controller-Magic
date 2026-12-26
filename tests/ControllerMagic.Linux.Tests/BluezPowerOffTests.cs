using Xunit;

namespace ControllerMagic.Tests;

public class BluezPowerOffTests
{
    private const string PadAddress = "AA:BB:CC:DD:EE:0F";
    private const ulong Pad = 0xAABBCCDDEE0F;

    private readonly List<string> _calls = [];
    private string _objects = "";

    private BluezPowerOff PowerOff => new(arguments =>
    {
        _calls.Add(string.Join(' ', arguments));
        return arguments.Contains("GetManagedObjects") ? _objects : "";
    });

    // As busctl 259 prints them, with fewer properties.
    private static string Objects(params string[] devices) =>
        """{"type":"a{oa{sa{sv}}}","data":[{"/org/bluez":{"org.bluez.AgentManager1":{}},"/org/bluez/hci0":{"org.bluez.Adapter1":{"Address":{"type":"s","data":"AA:BB:CC:DD:EE:0F"}}}"""
        + string.Concat(devices.Select(device => "," + device)) + "}]}";

    private static string Device(string adapter, string address, bool connected) =>
        $$$"""
        "/org/bluez/{{{adapter}}}/dev_{{{address.Replace(':', '_')}}}":{"org.bluez.Device1":{"Connected":{"type":"b","data":{{{(connected ? "true" : "false")}}} },"Name":{"type":"s","data":"Pad é"},"Address":{"type":"s","data":"{{{address}}}"}},"org.bluez.Battery1":{}}
        """;

    [Fact]
    public void ConnectedPad_IsDisconnectedFromTheAdapterItIsOn()
    {
        _objects = Objects(
            Device("hci0", "11:22:33:44:55:66", connected: true),
            Device("hci0", PadAddress, connected: false),
            Device("hci1", PadAddress, connected: true));

        Assert.True(PowerOff.TryPowerOff(Pad));
        Assert.Equal("call org.bluez /org/bluez/hci1/dev_AA_BB_CC_DD_EE_0F org.bluez.Device1 Disconnect", Assert.Single(_calls.Skip(1)));
    }

    [Fact]
    public void PadOnUsb_DisconnectsNothing()
    {
        _objects = Objects(Device("hci0", "11:22:33:44:55:66", connected: true), Device("hci0", PadAddress, connected: false));

        Assert.False(PowerOff.TryPowerOff(Pad));
        Assert.Single(_calls);
    }

    [Fact]
    public void Failure_IsNoPowerOff() =>
        Assert.False(new BluezPowerOff(_ => throw new InvalidOperationException("busctl failed")).TryPowerOff(Pad));
}
