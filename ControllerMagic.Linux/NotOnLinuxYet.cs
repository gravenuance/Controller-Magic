using System.Drawing;

namespace ControllerMagic;

// The parts of the app that have no Linux version yet. Each one reports that there is nothing to
// work with, and Program logs the list at start, so a feature that does nothing can be explained.
internal static class NotOnLinuxYet
{
    public const string Features =
        "the keyboard wheel, the shortcuts for videos and streaming services, changing the volume or sound output, switching an idle controller off, standing down for fullscreen games, moving windows to the cursor's screen, hiding the controller";
}

internal sealed class NoForegroundWindow : IForegroundWindow
{
    public ForegroundState Read(out nint window)
    {
        window = 0;
        return ForegroundState.None;
    }

    public string? ProcessName(nint window) => null;

    public ReadOnlySpan<char> Title(nint window) => [];

    public string ClassName(nint window) => "";
}

internal sealed class NoDesktopWindows : IDesktopWindows
{
    public Point CursorPosition => Point.Empty;

    public nint ForegroundWindow => 0;

    public bool IsTaskbarAt(Point point) => false;

    public nint MonitorAt(Point point) => 0;

    public nint MonitorOf(nint window) => 0;

    public HashSet<nint> TopLevelWindows() => [];

    public WindowReadiness Readiness(nint window) => WindowReadiness.NotAnAppWindow;

    public bool IsMinimized(nint window) => false;

    public void MoveToMonitor(nint window, nint monitor)
    {
    }
}

internal sealed class NoSoundOutputs : ISoundOutputs
{
    public IReadOnlyList<SoundOutput> Active() => [];

    public string? DefaultId() => null;

    public void SetDefault(string id)
    {
    }
}

// Does nothing rather than fail: a held button steps ten times a second, and each failure is logged.
internal sealed class NoSystemVolume : ISystemVolume, IVolumeEndpoint
{
    public IVolumeEndpoint Open() => this;

    public void Step(VolumeStep step)
    {
    }

    public bool IsMuted() => false;

    public void SetMuted(bool muted)
    {
    }

    public float Level() => 0;

    public void Dispose()
    {
    }
}

internal sealed class NoPowerOff : IControllerPowerOff
{
    public bool TryPowerOff(ulong bluetoothAddress) => false;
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
