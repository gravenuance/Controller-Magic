namespace ControllerMagic;

// The shared poll loop, connected to Linux.
internal static class LinuxPoller
{
    public static ControllerPoller Create(IDesktopInput input) => new(new PollerPlatform
    {
        Input = input,
        Foreground = new NoForegroundWindow(),
        Windows = new NoDesktopWindows(),
        SoundOutputs = new NoSoundOutputs(),
        Volume = new NoSystemVolume(),
        PowerOff = new NoPowerOff(),
        Passthrough = new GamepadPassthroughController(
            new NoHidHide(), TimeProvider.System, settingOn: () => false,
            action => Task.Run(action), _ => new DriverStatus(HidHideInstalled: false, NetworkAvailable: false),
            userObjectCount: () => 0, logResourceUsage: _ => { }),
        CreatePacer = () => new SleepPacer(),
        ShowsKeyboardWheel = false,
    });
}
