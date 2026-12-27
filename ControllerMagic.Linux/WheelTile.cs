using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ControllerMagic;

// One key of the keyboard wheel. A control each, so a change redraws only the tiles it touches.
internal sealed class WheelTile : Control
{
    // One pixel, on whole pixels: what the Windows version's outline comes out as.
    private static readonly ImmutablePen Outline = new(Tokens.Accent);
    private static readonly Point ToWholePixels = new(0.5, 0.5);

    private float _level;

    public string? Label { get; private set; }

    // level: how far it is lit, from 0 to 1.
    public void Update(string? label, float level)
    {
        if (label == Label && level == _level)
            return;

        Label = label;
        _level = level;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (Label is null)
            return;

        var centre = new Rect(Bounds.Size).Center;
        context.DrawEllipse(Tokens.Brush(WheelLook.TileColour(_level)), Outline, centre + ToWholePixels, Bounds.Width / 2, Bounds.Height / 2);
        var (letter, origin) = Tokens.BoldLetter(Label, WheelLook.TileFontSize * 96 / 72, Tokens.Ink, centre);
        context.DrawText(letter, origin);
    }
}
