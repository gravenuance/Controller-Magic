using System.Diagnostics;
using Xunit;

namespace ControllerMagic.Tests;

// The real busctl against python-dbusmock's BlueZ, on a bus of its own.
public sealed class BluezBusTests : IDisposable
{
    private const string PadAddress = "AA:BB:CC:DD:EE:0F";
    private const string PadPath = "/org/bluez/hci0/dev_AA_BB_CC_DD_EE_0F";
    private const ulong Pad = 0xAABBCCDDEE0F;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly Process _bus;
    private readonly string _address;
    private Process? _bluez;

    public BluezBusTests()
    {
        _bus = Process.Start(new ProcessStartInfo("/usr/bin/dbus-daemon", ["--session", "--nofork", "--print-address"]) { RedirectStandardOutput = true })!;
        _address = _bus.StandardOutput.ReadLine() ?? throw new InvalidOperationException("dbus-daemon didn't start");
    }

    public void Dispose()
    {
        foreach (var process in new[] { _bluez, _bus })
        {
            process?.Kill();
            process?.WaitForExit();
            process?.Dispose();
        }
    }

    private string Busctl(IReadOnlyList<string> arguments) =>
        SystemCommand.Run("/usr/bin/busctl", [$"--address={_address}", .. arguments], Patience);

    private void Mock(params string[] call) => Busctl(["call", "org.bluez", "/", "org.bluez.Mock", .. call]);

    private bool IsBluezOnTheBus() =>
        Busctl(["call", "org.freedesktop.DBus", "/", "org.freedesktop.DBus", "NameHasOwner", "s", "org.bluez"]).Trim() == "b true";

    private void StartBluezWithPad()
    {
        var start = new ProcessStartInfo("/usr/bin/python3", ["-m", "dbusmock", "--system", "--template", "bluez5"]) { RedirectStandardOutput = true };
        start.Environment["DBUS_SYSTEM_BUS_ADDRESS"] = _address;
        _bluez = Process.Start(start)!;
        Assert.True(SpinWait.SpinUntil(IsBluezOnTheBus, Patience), "python-dbusmock didn't start");
        Mock("AddAdapter", "ss", "hci0", "desk");
        Mock("AddDevice", "sss", "hci0", PadAddress, "Pad é");
        // One sets what the device says of itself, the other what Disconnect goes by.
        Mock("ConnectDevice", "ss", "hci0", PadAddress);
        Busctl(["call", "org.bluez", PadPath, "org.bluez.Device1", "Connect"]);
        // Its keys are numbers, which JSON doesn't have.
        Busctl(["call", "org.bluez", PadPath, "org.freedesktop.DBus.Mock", "UpdateProperties", "sa{sv}", "org.bluez.Device1", "1", "ManufacturerData", "a{qv}", "1", "76", "ay", "2", "1", "2"]);
    }

    [Fact]
    public void ConnectedPad_IsDisconnected()
    {
        StartBluezWithPad();

        Assert.True(new BluezPowerOff(Busctl).TryPowerOff(Pad));

        var failure = Assert.Throws<InvalidOperationException>(() => Busctl(["call", "org.bluez", PadPath, "org.bluez.Device1", "Disconnect"]));
        Assert.EndsWith("Not Connected", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NoBluetoothService_IsNoPowerOff() => Assert.False(new BluezPowerOff(Busctl).TryPowerOff(Pad));
}
