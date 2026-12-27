namespace ControllerMagic;

// Reads the controllers and hands out the one the user is holding. Made, used and disposed on one thread.
internal interface IPadReader : IDisposable
{
    // The pad in the user's hands as of the last TryGetLatest; null when none is connected.
    PadConnection? ActiveConnection { get; }

    // Every open pad as of the last TryGetLatest, which may refill this same list.
    IReadOnlyList<PadConnection> Connections { get; }

    ulong? BluetoothAddress { get; }

    BatteryLevel Battery { get; }

    // While true, TryGetLatest hands out a neutral pad that stands in for missing reports.
    bool ReportsStopped { get; }

    // Every pad shows the mode, so none keeps a stale colour once another takes over.
    void SetLightbar(Color color);

    // Something else sets the lightbar for a while (a fullscreen game); SetLightbar sends again after.
    void ReleaseLightbar();

    void SetPlayerLights(byte mask);

    // Call before TryGetLatest: it is what brings each pad's state up to date.
    void PumpEvents();

    bool TryGetLatest(out PadState state);
}
