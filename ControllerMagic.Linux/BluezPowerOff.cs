using System.Text.Json;

namespace ControllerMagic;

// Through busctl and BlueZ, Linux's Bluetooth service, which lets every user disconnect a device.
internal sealed class BluezPowerOff(Func<IReadOnlyList<string>, string> busctl) : IControllerPowerOff
{
    private const string Service = "org.bluez";
    private const string DeviceInterface = "org.bluez.Device1";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public BluezPowerOff()
        : this(arguments => SystemCommand.Run("/usr/bin/busctl", ["--system", .. arguments], Timeout))
    {
    }

    public bool TryPowerOff(ulong bluetoothAddress)
    {
        try
        {
            // A computer without Bluetooth has no BlueZ running, and waiting for it to start would be in vain.
            string objects = busctl(["--json=short", "--auto-start=no", "call", Service, "/", "org.freedesktop.DBus.ObjectManager", "GetManagedObjects"]);
            if (FindConnected(objects, bluetoothAddress) is not { } device)
            {
                AppLog.Default.Info("IdlePowerOff: couldn't switch the controller off, as it isn't connected over Bluetooth; it may be on USB");
                return false;
            }

            busctl(["call", Service, device, DeviceInterface, "Disconnect"]);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Default.Warning("IdlePowerOff: couldn't switch the controller off", ex);
            return false;
        }
    }

    // With two Bluetooth adapters a pad can be known to both, but connected to only one.
    private static string? FindConnected(string objects, ulong address)
    {
        using var reply = JsonDocument.Parse(objects);
        foreach (var entry in reply.RootElement.GetProperty("data")[0].EnumerateObject())
        {
            if (entry.Value.TryGetProperty(DeviceInterface, out var device)
                && Value(device, "Connected").GetBoolean()
                && IdlePowerOff.ParseBluetoothAddress(Value(device, "Address").GetString()) == address)
                return entry.Name;
        }

        return null;
    }

    private static JsonElement Value(JsonElement device, string property) => device.GetProperty(property).GetProperty("data");
}
