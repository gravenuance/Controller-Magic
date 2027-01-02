namespace ControllerMagic;

internal enum TouchClick
{
    None,
    Left,
    Right,
}

internal readonly record struct TouchpadMouseOutput(
    int Dx, int Dy, TouchClick Click, bool HoldLeft, int ScrollX = 0, int ScrollY = 0);

// Laptop-style touchpad: one finger moves the cursor, taps to left-click (two make a double-click),
// holds still to right-click, and presses the pad down to hold the left button for dragging. A second
// finger switches immediately to two-axis scrolling; pointing resumes only after all fingers lift.
internal sealed class TouchpadMouse
{
    private enum TouchMode
    {
        Idle,
        Pointing,
        Scrolling,
        WaitingForAllUp,
    }

    internal static readonly TimeSpan TapMaxDuration = TimeSpan.FromMilliseconds(250);
    internal static readonly TimeSpan LongPressDuration = TimeSpan.FromMilliseconds(500);

    // Travel, as a fraction of the pad's width, a touch may drift and still count as a tap or hold.
    private const float TapSlop = 0.02f;

    // The DualSense pad reports 1920x1080 units, so a normalised vertical step covers less ground.
    internal const float PadAspect = 1080f / 1920f;

    private readonly TimeProvider _clock;
    private TouchMode _mode;
    private int _pointingSlot;
    private float _lastX;
    private float _lastY;
    private float _travel;
    private long _touchStartedAt;
    private bool _pressedDuringTouch;
    private bool _longPressFired;
    private double _dxRemainder;
    private double _dyRemainder;
    private double _scrollXRemainder;
    private double _scrollYRemainder;

    public TouchpadMouse(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
    }

    // Finger positions are 0..1 from the pad's top-left corner.
    public TouchpadMouseOutput Update(
        TouchFinger first, TouchFinger second, bool padPressed, float pixelsPerPadWidth)
    {
        if (!first.Active && !second.Active)
        {
            var click = _mode == TouchMode.Pointing ? EndPointing() : TouchClick.None;
            Reset();
            return new TouchpadMouseOutput(0, 0, click, padPressed);
        }

        if (first.Active && second.Active)
            return UpdateTwoFingers(first, second, padPressed, pixelsPerPadWidth);

        int slot = first.Active ? 0 : 1;
        var finger = first.Active ? first : second;
        return UpdateOneFinger(slot, finger.X, finger.Y, padPressed, pixelsPerPadWidth);
    }

    // Forgets the current touch, e.g. on pad disconnect, gate block, or switching to the on-screen keyboard.
    public void Reset()
    {
        _mode = TouchMode.Idle;
        _dxRemainder = 0;
        _dyRemainder = 0;
        _scrollXRemainder = 0;
        _scrollYRemainder = 0;
    }

    private TouchpadMouseOutput UpdateOneFinger(
        int slot, float x, float y, bool padPressed, float pixelsPerPadWidth)
    {
        switch (_mode)
        {
            case TouchMode.Idle:
                BeginPointing(slot, x, y, padPressed);
                return new TouchpadMouseOutput(0, 0, TouchClick.None, padPressed);

            case TouchMode.Pointing:
                _pressedDuringTouch |= padPressed;
                if (slot != _pointingSlot)
                {
                    // Active finger slot swapped in a single tick: re-anchor without a jump or tap.
                    _pointingSlot = slot;
                    _lastX = x;
                    _lastY = y;
                    _dxRemainder = 0;
                    _dyRemainder = 0;
                    _pressedDuringTouch = true;
                    return new TouchpadMouseOutput(0, 0, TouchClick.None, padPressed);
                }

                float stepX = x - _lastX;
                float stepY = (y - _lastY) * PadAspect;
                _lastX = x;
                _lastY = y;
                _travel += MathF.Sqrt(stepX * stepX + stepY * stepY);

                int dx = Accumulate(stepX, pixelsPerPadWidth, ref _dxRemainder);
                int dy = Accumulate(stepY, pixelsPerPadWidth, ref _dyRemainder);
                return new TouchpadMouseOutput(dx, dy, CheckLongPress(), padPressed);

            case TouchMode.Scrolling:
                _mode = TouchMode.WaitingForAllUp;
                _scrollXRemainder = 0;
                _scrollYRemainder = 0;
                return new TouchpadMouseOutput(0, 0, TouchClick.None, padPressed);

            case TouchMode.WaitingForAllUp:
            default:
                return new TouchpadMouseOutput(0, 0, TouchClick.None, padPressed);
        }
    }

    private TouchpadMouseOutput UpdateTwoFingers(
        TouchFinger first, TouchFinger second, bool padPressed, float pixelsPerPadWidth)
    {
        float midX = (first.X + second.X) * 0.5f;
        float midY = (first.Y + second.Y) * 0.5f;

        if (_mode != TouchMode.Scrolling)
        {
            BeginScrolling(midX, midY);
            return new TouchpadMouseOutput(0, 0, TouchClick.None, padPressed);
        }

        float stepX = midX - _lastX;
        float stepY = (midY - _lastY) * PadAspect;
        _lastX = midX;
        _lastY = midY;

        // Matches right-stick scroll direction: up is positive Y (scroll up), right is positive X (scroll right).
        int scrollX = Accumulate(stepX, pixelsPerPadWidth, ref _scrollXRemainder);
        int scrollY = Accumulate(-stepY, pixelsPerPadWidth, ref _scrollYRemainder);
        return new TouchpadMouseOutput(0, 0, TouchClick.None, padPressed, scrollX, scrollY);
    }

    private void BeginPointing(int slot, float x, float y, bool padPressed)
    {
        _mode = TouchMode.Pointing;
        _pointingSlot = slot;
        _lastX = x;
        _lastY = y;
        _travel = 0;
        _touchStartedAt = _clock.GetTimestamp();
        _pressedDuringTouch = padPressed;
        _longPressFired = false;
    }

    private void BeginScrolling(float midX, float midY)
    {
        _mode = TouchMode.Scrolling;
        _lastX = midX;
        _lastY = midY;
        _dxRemainder = 0;
        _dyRemainder = 0;
        _scrollXRemainder = 0;
        _scrollYRemainder = 0;
    }

    private bool IsStillGesture => !_pressedDuringTouch && !_longPressFired && _travel <= TapSlop;

    private TouchClick CheckLongPress()
    {
        if (!IsStillGesture || _clock.GetElapsedTime(_touchStartedAt) < LongPressDuration)
            return TouchClick.None;

        _longPressFired = true;
        return TouchClick.Right;
    }

    private TouchClick EndPointing()
    {
        bool isTap = IsStillGesture && _clock.GetElapsedTime(_touchStartedAt) <= TapMaxDuration;
        return isTap ? TouchClick.Left : TouchClick.None;
    }

    // Sub-unit remainders carry over so slow slides and slow scrolls still move smoothly instead of truncating to zero.
    private static int Accumulate(float step, float scale, ref double remainder)
    {
        double exact = step * (double)scale + remainder;
        int whole = (int)exact;
        remainder = exact - whole;
        return whole;
    }
}
