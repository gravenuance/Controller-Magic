namespace ControllerMagic;

// Hides every controller by running controller-magic-pad.service, which also reads them meanwhile.
// docs/adr/0007-hiding-a-pad-on-linux.md
internal sealed class PadHiding(Func<IReadOnlyList<string>, string> systemctl, string unitFile, string recordFile) : IHidHide
{
    private const string Unit = "controller-magic-pad.service";

    // Longer than the unit's own limits for stopping and starting, after which systemd gives up.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(65);

    private volatile bool _isOn;

    public PadHiding()
        : this(
            arguments => SystemCommand.Run("/usr/bin/systemctl", arguments, Timeout),
            $"/usr/lib/systemd/system/{Unit}",
            "/run/controller-magic-hiding")
    {
    }

    // Hiding has to be undone: the service stopped answering but may still run, or a controller didn't come back.
    // Raised on the poll thread or the one that changes the hiding.
    public event Action? Lost;

    // Whether the service has the controllers.
    public bool IsOn => _isOn;

    // Only the installed package has it.
    public bool IsInstalled => File.Exists(unitFile);

    // The service hides them from everyone but itself.
    public void EnsureAppAllowListed()
    {
    }

    public BlockResult BlockDevice(string deviceInterfacePath) => BlockResult.NotNeeded;

    public bool SetCloakingEnabled(bool enabled)
    {
        bool wasOn = _isOn;
        // First, so the poll thread doesn't take the reader's end for a failure.
        _isOn = false;
        bool done = Tell(enabled ? "start" : "stop");
        // Stopping a stopped service does nothing, so only another run of it gives back what the last one didn't.
        if (done && !enabled && SomeAreAway)
        {
            AppLog.Default.Warning("PadHiding: not every controller came back, trying again");
            Tell("start");
            done = Tell("stop");
        }

        _isOn = done ? enabled : wasOn;
        if (_isOn || !SomeAreAway)
            return done;

        AppLog.Default.Warning("PadHiding: a controller is still away");
        Lost?.Invoke();
        return false;
    }

    // The service's own list of what it hid, gone once all of it is back: systemd calls a stop a success either way.
    private bool SomeAreAway => File.Exists(recordFile);

    private bool Tell(string verb)
    {
        try
        {
            systemctl(["--no-ask-password", verb, Unit]);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Default.Warning($"PadHiding: couldn't {verb} the service", ex);
            return false;
        }
    }

    public void ReportLost()
    {
        if (!_isOn)
            return;

        _isOn = false;
        Lost?.Invoke();
    }
}
