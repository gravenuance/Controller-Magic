namespace ControllerMagic;

// The shared poll loop, connected to Windows.
internal static class WindowsPoller
{
    public static ControllerPoller Create() => new(new PollerPlatform
    {
        Input = new Win32DesktopInput(),
        Foreground = new Win32ForegroundWindow(),
        Windows = new Win32DesktopWindows(),
        SoundOutputs = new CoreAudioSoundOutputs(),
        Volume = new CoreAudioVolume(),
        PowerOff = new BluetoothPowerOff(),
        Passthrough = new GamepadPassthroughController(
            new HidHideBridge(), TimeProvider.System, () => AppSettings.Instance.UseHidHide,
            action => Task.Run(action), DriverDependency.Detect,
            ResourceUsageMonitor.GetUserObjectCount, ResourceUsageMonitor.LogSnapshot),
        CreatePadReader = () => new Sdl3PadReader(TimeProvider.System),
        CreatePacer = () => new PollPacer(),
    });
}
