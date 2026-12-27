namespace ControllerMagic;

// The shared poll loop, connected to Linux.
internal static class LinuxPoller
{
    public static ControllerPoller Create(IDesktopInput input, SoundServer sound, IShellExtension shell) => new(new PollerPlatform
    {
        Input = input,
        Foreground = new GnomeForegroundWindow(shell, new ProcessNameCache()),
        Windows = new GnomeDesktopWindows(shell),
        SoundOutputs = new LinuxSoundOutputs(sound),
        Volume = new LinuxVolume(sound),
        PowerOff = new BluezPowerOff(),
        Passthrough = new GamepadPassthroughController(
            new NoHidHide(), TimeProvider.System, settingOn: () => false,
            action => Task.Run(action), _ => new DriverStatus(HidHideInstalled: false, NetworkAvailable: false),
            userObjectCount: () => 0, logResourceUsage: _ => { }),
        CreatePacer = () => new SleepPacer(),
    });
}
