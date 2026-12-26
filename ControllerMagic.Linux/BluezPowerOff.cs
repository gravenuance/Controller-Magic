using System.Text.RegularExpressions;

namespace ControllerMagic;

// Through busctl and BlueZ, Linux's Bluetooth service, which lets every user disconnect a device.
internal sealed partial class BluezPowerOff(Func<IReadOnlyList<string>, string> busctl) : IControllerPowerOff
{
    private const string DeviceInterface = "org.bluez.Device1";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // The poll thread waits for the answers, so questions get little time. BlueZ itself takes 2 seconds
    // before it cuts a link.
    private const int AnswerSeconds = 1;
    private const int DisconnectSeconds = 4;

    [GeneratedRegex("\"(?<path>/org/bluez/[^/\"]+/dev_(?<address>[0-9A-F_]{17}))\"", RegexOptions.CultureInvariant)]
    private static partial Regex DevicePath { get; }

    public BluezPowerOff()
        : this(arguments => SystemCommand.Run("/usr/bin/busctl", ["--system", .. arguments], Timeout))
    {
    }

    public bool TryPowerOff(ulong bluetoothAddress)
    {
        try
        {
            if (KnownDevices(bluetoothAddress).FirstOrDefault(IsConnected) is not { } device)
            {
                AppLog.Default.Info("IdlePowerOff: couldn't switch the controller off, as it isn't connected over Bluetooth; it may be on USB");
                return false;
            }

            Call(DisconnectSeconds, device, DeviceInterface, "Disconnect");
            return true;
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Default.Warning("IdlePowerOff: couldn't switch the controller off", ex);
            return false;
        }
    }

    // One for each Bluetooth adapter that knows the pad. Read from the text for people, because the
    // JSON of busctl 259.5 and older fails on what some Bluetooth devices nearby send.
    private IEnumerable<string> KnownDevices(ulong address) =>
        DevicePath.Matches(Call(AnswerSeconds, "/", "org.freedesktop.DBus.ObjectManager", "GetManagedObjects"))
            .Where(match => IdlePowerOff.ParseBluetoothAddress(match.Groups["address"].Value.Replace('_', ':')) == address)
            .Select(match => match.Groups["path"].Value)
            .Distinct();

    private bool IsConnected(string device) =>
        Call(AnswerSeconds, device, "org.freedesktop.DBus.Properties", "Get", "ss", DeviceInterface, "Connected").Trim() == "v b true";

    // Without starting BlueZ: where it isn't running there is no Bluetooth, and nothing to wait for.
    private string Call(int seconds, string path, string owner, string method, params string[] arguments) =>
        busctl([$"--timeout={seconds}", "--auto-start=no", "call", "org.bluez", path, owner, method, .. arguments]);
}
