namespace ControllerMagic;

internal enum BlockResult
{
    AlreadyBlocked,
    NewlyBlocked,
    Failed,
}

// The HidHide operations passthrough needs, so its state machine can run against a fake in tests.
internal interface IHidHide
{
    bool IsInstalled { get; }
    void EnsureAppAllowListed();
    BlockResult BlockDevice(string deviceInterfacePath);
    // False when HidHide didn't take the change.
    bool SetCloakingEnabled(bool enabled);
}
