namespace ControllerMagic;

internal readonly record struct TouchFinger(bool Active, float X, float Y);

internal struct PadState
{
    public bool IsConnected;

    public short LeftThumbX;
    public short LeftThumbY;
    public short RightThumbX;
    public short RightThumbY;

    public byte LeftTrigger;
    public byte RightTrigger;

    public PadButtons Buttons;

    // First and second fingers on the touchpad, 0..1 from the top-left corner; only pads with a touchpad set these.
    // Kept as flat value fields so PadReply can cross the Linux pad-service socket as raw bytes.
    public bool TouchActive;
    public float TouchX;
    public float TouchY;

    public bool Touch2Active;
    public float Touch2X;
    public float Touch2Y;

    internal readonly TouchFinger FirstFinger => new(TouchActive, TouchX, TouchY);
    internal readonly TouchFinger SecondFinger => new(Touch2Active, Touch2X, Touch2Y);
    internal readonly bool AnyTouchActive => TouchActive || Touch2Active;
}