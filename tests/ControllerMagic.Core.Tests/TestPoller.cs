namespace ControllerMagic.Tests;

internal static class TestPoller
{
    // A poller whose system is all fakes; a test passes in the ones it looks at.
    public static ControllerPoller Create(
        GamepadPassthroughController? passthrough = null, FakeDesktopInput? input = null,
        FakeForegroundWindow? foreground = null, Func<IPollPacer>? createPacer = null, bool showsKeyboardWheel = true,
        FakeSoundOutputs? soundOutputs = null)
    {
        var poller = new ControllerPoller(new PollerPlatform
        {
            Input = input ?? new FakeDesktopInput(),
            Foreground = foreground ?? new FakeForegroundWindow(),
            Windows = new FakeDesktopWindows(),
            SoundOutputs = soundOutputs ?? new FakeSoundOutputs(),
            Volume = new FakeVolume(),
            PowerOff = new FakePowerOff(),
            Passthrough = passthrough ?? new PassthroughHarness { SettingOn = false }.Controller,
            CreatePadReader = () => new Sdl3PadReader(TimeProvider.System),
            CreatePacer = createPacer ?? (() => throw new InvalidOperationException("Only a test that starts the loop needs a pacer.")),
        });
        if (showsKeyboardWheel)
            poller.KeyboardModeChanged += _ => { };
        return poller;
    }
}
