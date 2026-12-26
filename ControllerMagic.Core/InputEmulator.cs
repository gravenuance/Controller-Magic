namespace ControllerMagic;

internal enum InputAction
{
    KeyDown,
    KeyUp,
    LeftDown,
    LeftUp,
    RightDown,
    RightUp,
    ScrollVertical,
    ScrollHorizontal,
}

// Key is set for the key actions only, and Delta, in 1/120 of a wheel notch, for the scroll ones.
internal readonly record struct InputEvent(InputAction Action, VirtualKey Key = VirtualKey.None, int Delta = 0);

// The desktop the synthesized input goes to.
internal interface IDesktopInput
{
    // False when the system dropped any of it, which the implementation logs.
    bool Send(ReadOnlySpan<InputEvent> inputs);

    Point CursorPosition { get; }

    Rectangle VirtualScreen { get; }

    void SetCursorPosition(Point position);

    // Resets the display and sleep idle timers, as real input would.
    void KeepDisplayAwake();
}

internal sealed class InputEmulator(IDesktopInput desktop)
{
    private bool _leftIsDown;

    public void MouseWheelVertical(int delta) => Send(new InputEvent(InputAction.ScrollVertical, Delta: delta));

    public void MouseWheelHorizontal(int delta) => Send(new InputEvent(InputAction.ScrollHorizontal, Delta: delta));

    // The cursor is placed rather than moved: relative moves go through Windows' "Enhance pointer
    // precision" acceleration on top of the stick's own curve, and absolute input lands 1 px short
    // most of the time, where the next move would start. Placing it isn't input, so the display is
    // kept awake separately.
    public void MoveMouse(int dx, int dy)
    {
        var screen = desktop.VirtualScreen;
        if (screen.Width <= 0 || screen.Height <= 0)
            return;

        var cursor = desktop.CursorPosition;
        desktop.SetCursorPosition(new Point(
            Math.Clamp(cursor.X + dx, screen.Left, screen.Right - 1),
            Math.Clamp(cursor.Y + dy, screen.Top, screen.Bottom - 1)));
        desktop.KeepDisplayAwake();
    }

    // Committed only once the system accepts it: Windows drops input aimed at an elevated window, and
    // the caller re-asserts the wanted state every tick, so a dropped press or release is retried.
    public void SetLeftButtonState(bool pressed)
    {
        if (pressed == _leftIsDown) return;
        if (Send(new InputEvent(pressed ? InputAction.LeftDown : InputAction.LeftUp)))
            _leftIsDown = pressed;
    }

    public void LeftClick() => desktop.Send([new(InputAction.LeftDown), new(InputAction.LeftUp)]);

    public void RightClick() => desktop.Send([new(InputAction.RightDown), new(InputAction.RightUp)]);

    public void SendKey(VirtualKey key) => desktop.Send([new(InputAction.KeyDown, key), new(InputAction.KeyUp, key)]);

    // One batch, so nothing typed or clicked in between can land with the modifier held.
    public void SendKeyWithModifier(VirtualKey modifier, VirtualKey key) => desktop.Send(
    [
        new(InputAction.KeyDown, modifier),
        new(InputAction.KeyDown, key),
        new(InputAction.KeyUp, key),
        new(InputAction.KeyUp, modifier),
    ]);

    public void LeftClickWithModifier(VirtualKey modifier) => desktop.Send(
    [
        new(InputAction.KeyDown, modifier),
        new(InputAction.LeftDown),
        new(InputAction.LeftUp),
        new(InputAction.KeyUp, modifier),
    ]);

    private bool Send(InputEvent input) => desktop.Send([input]);
}
