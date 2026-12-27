namespace ControllerMagic;

// Hides every controller by running controller-magic-pad.service, which also reads them meanwhile.
// docs/adr/0007-hiding-a-pad-on-linux.md
internal sealed class PadHiding(Func<IReadOnlyList<string>, string> systemctl, string unitFile) : IHidHide
{
    private const string Unit = "controller-magic-pad.service";

    // Longer than the unit's own limits for stopping and starting, after which systemd gives up.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(65);

    private volatile bool _isOn;

    public PadHiding()
        : this(arguments => SystemCommand.Run("/usr/bin/systemctl", arguments, Timeout), $"/usr/lib/systemd/system/{Unit}")
    {
    }

    // Raised on the poll thread when the service stopped answering; it may still run.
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
        try
        {
            systemctl(["--no-ask-password", enabled ? "start" : "stop", Unit]);
            _isOn = enabled;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Default.Warning($"PadHiding: couldn't {(enabled ? "hide the controllers" : "give the controllers back")}", ex);
            _isOn = wasOn;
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
