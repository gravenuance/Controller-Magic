namespace ControllerMagic;

// Waits between poll ticks; made, used and disposed on the poll thread.
internal interface IPollPacer : IDisposable
{
    void Wait(int milliseconds);
}

// What the poll loop needs from the system it runs on.
internal sealed record PollerPlatform
{
    public required IDesktopInput Input { get; init; }

    public required IForegroundWindow Foreground { get; init; }

    public required IDesktopWindows Windows { get; init; }

    public required ISoundOutputs SoundOutputs { get; init; }

    public required ISystemVolume Volume { get; init; }

    public required IControllerPowerOff PowerOff { get; init; }

    public required GamepadPassthroughController Passthrough { get; init; }

    public required Func<IPollPacer> CreatePacer { get; init; }

    // Whether something draws the keyboard wheel; without it on screen, keyboard mode is only a dead mouse.
    public required bool ShowsKeyboardWheel { get; init; }
}
