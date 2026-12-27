using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ControllerMagic;

// The letter just typed, large in the empty middle of the wheel, fading out.
internal sealed class KeyEcho : Control
{
    // Fades letter and outline as one, or the outline would show through the letter.
    private static readonly RenderOptions AsOne = new() { RequiresFullOpacityHandling = true };

    private readonly KeyEchoAnimation _animation;
    // The letter's shape at full size, built once per echo; each frame only scales it.
    private Geometry? _letter;
    private EchoFrame _frame;

    public KeyEcho(TimeProvider clock)
    {
        _animation = new KeyEchoAnimation(clock);
        Width = Height = WheelLook.EchoSize;
        IsVisible = false;
    }

    // Restarts the fade with this letter.
    public void Start(char letter)
    {
        var (text, origin) = Tokens.BoldLetter(
            char.ToUpperInvariant(letter).ToString(), WheelLook.EchoLetterSize, Tokens.Accent, middle: default);
        _letter = text.BuildGeometry(origin);
        _animation.Start();
        Advance();
    }

    public void Stop()
    {
        _animation.Stop();
        IsVisible = false;
    }

    public void Advance()
    {
        var current = _animation.Current();
        IsVisible = current is not null;
        if (current is not { } frame)
            return;

        _frame = frame;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_letter is null)
            return;

        // Scaled about the middle, with the pen scaled back so the outline keeps its width.
        var middle = new Rect(Bounds.Size).Center;
        var outline = new ImmutablePen(Brushes.Black, WheelLook.EchoOutline / _frame.Scale, lineJoin: PenLineJoin.Round);
        using (context.PushRenderOptions(AsOne))
        using (context.PushOpacity(_frame.Opacity))
        using (context.PushTransform(Matrix.CreateScale(_frame.Scale, _frame.Scale) * Matrix.CreateTranslation(middle.X, middle.Y)))
        {
            context.DrawGeometry(null, outline, _letter);
            context.DrawGeometry(Tokens.Accent, null, _letter);
        }
    }
}
