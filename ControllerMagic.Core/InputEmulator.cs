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

    // Moves the cursor by this many pixels, stops it at the desktop's edge, and counts as use, so the
    // display stays on. Relative because Wayland lets no app read or place the cursor.
    void MoveCursor(int dx, int dy);
}

internal sealed class InputEmulator(IDesktopInput desktop)
{
    private bool _leftIsDown;

    public void MouseWheelVertical(int delta) => Send(new InputEvent(InputAction.ScrollVertical, Delta: delta));

    public void MouseWheelHorizontal(int delta) => Send(new InputEvent(InputAction.ScrollHorizontal, Delta: delta));

    public void MoveMouse(int dx, int dy) => desktop.MoveCursor(dx, dy);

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
