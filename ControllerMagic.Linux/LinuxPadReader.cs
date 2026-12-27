using System.Drawing;
using System.Net.Sockets;

namespace ControllerMagic;

// Reads the controllers in this process, and through the service while they are hidden, when this process
// can't open them.
internal sealed class LinuxPadReader(PadHiding hiding, Func<IPadReader> readHere, Func<RemotePadReader> connect) : IPadReader
{
    private IPadReader _reader = readHere();

    private RemotePadReader? Remote => _reader as RemotePadReader;

    public PadConnection? ActiveConnection => _reader.ActiveConnection;

    public IReadOnlyList<PadConnection> Connections => _reader.Connections;

    public ulong? BluetoothAddress => _reader.BluetoothAddress;

    public BatteryLevel Battery => _reader.Battery;

    public bool ReportsStopped => _reader.ReportsStopped;

    public void SetLightbar(Color color) => _reader.SetLightbar(color);

    public void ReleaseLightbar() => _reader.ReleaseLightbar();

    public void SetPlayerLights(byte mask) => _reader.SetPlayerLights(mask);

    public void PumpEvents()
    {
        if (hiding.IsOn && Remote is null)
            SwitchToService();
        else if (!hiding.IsOn && Remote is not null)
            ReadWith(readHere());

        _reader.PumpEvents();
    }

    public bool TryGetLatest(out PadState state)
    {
        bool found = _reader.TryGetLatest(out state);
        // The next PumpEvents goes back to reading here.
        if (Remote is { IsLost: true })
            hiding.ReportLost();
        return found;
    }

    private void SwitchToService()
    {
        try
        {
            ReadWith(connect());
        }
        catch (SocketException ex)
        {
            AppLog.Default.Warning("LinuxPadReader: the pad reader doesn't take connections", ex);
            hiding.ReportLost();
        }
    }

    private void ReadWith(IPadReader reader)
    {
        _reader.Dispose();
        _reader = reader;
    }

    public void Dispose() => _reader.Dispose();
}
