namespace ControllerMagic;

// The shared poll loop, connected to Linux.
internal static class LinuxPoller
{
    public static ControllerPoller Create(IDesktopInput input, SoundServer sound, IShellExtension shell, PadHiding hiding)
    {
        var passthrough = new GamepadPassthroughController(
            hiding, TimeProvider.System, () => AppSettings.Instance.UseHidHide,
            action => Task.Run(action), service => new DriverStatus(service.IsInstalled, NetworkAvailable: false),
            userObjectCount: () => 0, logResourceUsage: _ => { });
        hiding.Lost += passthrough.CloakLost;

        return new ControllerPoller(new PollerPlatform
        {
            Input = input,
            Foreground = new GnomeForegroundWindow(shell, new ProcessNameCache()),
            Windows = new GnomeDesktopWindows(shell),
            SoundOutputs = new LinuxSoundOutputs(sound),
            Volume = new LinuxVolume(sound),
            PowerOff = new BluezPowerOff(),
            Passthrough = passthrough,
            CreatePadReader = () => new LinuxPadReader(
                hiding, () => new Sdl3PadReader(TimeProvider.System), () => RemotePadReader.Connect(PadLink.SocketPath)),
            CreatePacer = () => new SleepPacer(),
        });
    }
}
