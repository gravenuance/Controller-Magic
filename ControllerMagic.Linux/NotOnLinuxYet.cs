namespace ControllerMagic;

// The parts of the app that have no Linux version yet. Each one reports that there is nothing to
// work with, and Program logs the list at start, so a feature that does nothing can be explained.
internal static class NotOnLinuxYet
{
    public const string Features = "hiding the controller";
}

internal sealed class NoHidHide : IHidHide
{
    public bool IsInstalled => false;

    public void EnsureAppAllowListed()
    {
    }

    public BlockResult BlockDevice(string deviceInterfacePath) => BlockResult.Failed;

    public bool SetCloakingEnabled(bool enabled) => false;
}
