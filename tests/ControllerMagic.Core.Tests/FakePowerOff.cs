namespace ControllerMagic.Tests;

internal sealed class FakePowerOff : IControllerPowerOff
{
    public List<ulong> Calls { get; } = [];

    public bool Succeeds { get; set; } = true;

    public bool TryPowerOff(ulong bluetoothAddress)
    {
        Calls.Add(bluetoothAddress);
        return Succeeds;
    }
}
