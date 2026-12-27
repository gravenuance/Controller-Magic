using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ControllerMagic;

// The shared palette as Avalonia brushes, with fonts that stand in for the Windows version's:
// Selawik is Microsoft's own open font with Segoe UI's measurements, Inconsolata is close to Consolas.
internal static class Tokens
{
    public static readonly ImmutableSolidColorBrush Bg = Brush(Palette.Bg);
    public static readonly ImmutableSolidColorBrush Surface = Brush(Palette.Surface);
    public static readonly ImmutableSolidColorBrush Surface2 = Brush(Palette.Surface2);
    public static readonly ImmutableSolidColorBrush Line = Brush(Palette.Line);
    public static readonly ImmutableSolidColorBrush Ink = Brush(Palette.Ink);
    public static readonly ImmutableSolidColorBrush Muted = Brush(Palette.Muted);
    public static readonly ImmutableSolidColorBrush Accent = Brush(Palette.Accent);
    public static readonly ImmutableSolidColorBrush Good = Brush(Palette.Good);
    public static readonly ImmutableSolidColorBrush TitlebarBg = Brush(Palette.TitlebarBg);
    public static readonly ImmutableSolidColorBrush NavSelected = Brush(Palette.NavSelected);

    public static readonly FontFamily UiFont = new("avares://controller-magic/Assets#Selawik");
    public static readonly FontFamily MonoFont = new("avares://controller-magic/Assets#Inconsolata SemiExpanded");

    private static readonly Typeface Bold = new(UiFont, weight: FontWeight.Bold);

    // How much lower Selawik's letters sit in their line than Segoe UI's, as a part of the font size.
    private const double UiFontDrop = 1.0 / 30;

    // The Windows version's sizes, which are in points, at 96 pixels to 72 points.
    public const double UiFontSize = 9.5 * 96 / 72;
    public const double CaptionFontSize = 7.75 * 96 / 72;
    public const double MonoFontSize = 8.75 * 96 / 72;
    public const double ChipFontSize = 8.25 * 96 / 72;
    public const double FieldFontSize = 9.0 * 96 / 72;

    // A single letter, and where to draw it to have it in the middle of that point as on Windows.
    public static (FormattedText Text, Point Origin) BoldLetter(string letter, double size, IBrush brush, Point middle)
    {
        var text = new FormattedText(letter, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Bold, size, brush);
        return (text, middle - new Point(text.Width / 2, text.Height / 2 + size * UiFontDrop));
    }

    public static Color WithAlpha(System.Drawing.Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    // The first colour moved this far towards the second.
    public static ImmutableSolidColorBrush Blend(System.Drawing.Color from, System.Drawing.Color to, double amount)
    {
        byte Channel(byte a, byte b) => (byte)(a + ((b - a) * amount));
        return new ImmutableSolidColorBrush(Color.FromRgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B)));
    }

    public static ImmutableSolidColorBrush Brush(System.Drawing.Color color) => new(WithAlpha(color, color.A));
}
