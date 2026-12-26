namespace ControllerMagic;

// Turns the app's input into kernel input events. Poll thread only.
internal sealed class UinputDesktopInput(UinputDesktopInput.EventWriter write, Action<TimeSpan> pause) : IDesktopInput
{
    // Throws IOException when the kernel doesn't take the events.
    internal delegate void EventWriter(ReadOnlySpan<EvdevEvent> events);

    // The most InputEmulator sends at once.
    private const int StackBatch = 4;

    // A scroll is the most: high-resolution, whole notch and sync.
    private const int MaxEventsPerInput = 3;

    private const int WheelNotch = 120;

    // libinput, which most desktops read input through, takes a click under 25 ms for a worn switch
    // bouncing, and reports its release that much later.
    private static readonly TimeSpan ClickSettleTime = TimeSpan.FromMilliseconds(30);

    private int _verticalRemainder;
    private int _horizontalRemainder;
    private bool _writeFailing;

    public bool Send(ReadOnlySpan<InputEvent> inputs)
    {
        if (inputs.IsEmpty)
            return true;

        Span<EvdevEvent> events = inputs.Length <= StackBatch
            ? stackalloc EvdevEvent[StackBatch * MaxEventsPerInput]
            : new EvdevEvent[inputs.Length * MaxEventsPerInput];
        int count = 0;
        for (int i = 0; i < inputs.Length; i++)
        {
            count += Translate(inputs[i], events[count..]);
            // One sync each: a press and its release in one group could be read as nothing happening.
            events[count++] = Evdev.Sync;

            // What follows a click in one batch is the release of its modifier, which must outlast it.
            if (inputs[i].Action is InputAction.LeftUp or InputAction.RightUp && i < inputs.Length - 1)
            {
                if (!TryWrite(events[..count]))
                    return false;
                pause(ClickSettleTime);
                count = 0;
            }
        }

        return TryWrite(events[..count]);
    }

    // The desktop stops the cursor at the screen's edge, and any movement keeps the display on.
    public void MoveCursor(int dx, int dy) => TryWrite(
    [
        new(Evdev.TypeRelative, Evdev.RelativeX, dx),
        new(Evdev.TypeRelative, Evdev.RelativeY, dy),
        Evdev.Sync,
    ]);

    // Returns how many events it wrote.
    private int Translate(InputEvent input, Span<EvdevEvent> events)
    {
        switch (input.Action)
        {
            case InputAction.KeyDown:
                events[0] = Key(Evdev.KeyCode(input.Key), pressed: true);
                return 1;
            case InputAction.KeyUp:
                events[0] = Key(Evdev.KeyCode(input.Key), pressed: false);
                return 1;
            case InputAction.LeftDown:
                events[0] = Key(Evdev.ButtonLeft, pressed: true);
                return 1;
            case InputAction.LeftUp:
                events[0] = Key(Evdev.ButtonLeft, pressed: false);
                return 1;
            case InputAction.RightDown:
                events[0] = Key(Evdev.ButtonRight, pressed: true);
                return 1;
            case InputAction.RightUp:
                events[0] = Key(Evdev.ButtonRight, pressed: false);
                return 1;
            case InputAction.ScrollVertical:
                return Scroll(input.Delta, Evdev.RelativeWheelHighRes, Evdev.RelativeWheel, ref _verticalRemainder, events);
            case InputAction.ScrollHorizontal:
                return Scroll(input.Delta, Evdev.RelativeHorizontalWheelHighRes, Evdev.RelativeHorizontalWheel, ref _horizontalRemainder, events);
            default:
                throw new InvalidOperationException($"Unhandled input action {input.Action}");
        }
    }

    private static EvdevEvent Key(ushort code, bool pressed) => new(Evdev.TypeKey, code, pressed ? 1 : 0);

    // The kernel leaves it to the device to report whole notches next to the high-resolution steps.
    private static int Scroll(int delta, ushort highResAxis, ushort notchAxis, ref int remainder, Span<EvdevEvent> events)
    {
        events[0] = new(Evdev.TypeRelative, highResAxis, delta);

        // What was left of a notch the other way doesn't count towards this one.
        if (Math.Sign(remainder) != Math.Sign(delta))
            remainder = 0;

        (int notches, remainder) = Math.DivRem(remainder + delta, WheelNotch);
        if (notches == 0)
            return 1;

        events[1] = new(Evdev.TypeRelative, notchAxis, notches);
        return 2;
    }

    // Logged once per run of failures, since the poll loop tries again every tick.
    private bool TryWrite(ReadOnlySpan<EvdevEvent> events)
    {
        try
        {
            write(events);
            _writeFailing = false;
            return true;
        }
        catch (IOException ex)
        {
            if (!_writeFailing)
                AppLog.Default.Warning("UinputDesktopInput: the kernel refused the input", ex);
            _writeFailing = true;
            return false;
        }
    }
}
