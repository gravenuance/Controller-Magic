namespace ControllerMagic;

// The size and place of the message a SoundMessage is shown in, in pixels at 100% scaling.
internal static class ToastLook
{
    public const int Height = 44;
    public const int SidePadding = 14;
    public const int IconGap = 10;
    public const int MaxTextWidth = 600;

    // Between the message and the bottom of the screen's free area.
    public const int BottomMargin = 48;

    public static readonly TimeSpan ShownFor = TimeSpan.FromSeconds(1.5);
}
