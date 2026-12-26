using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ControllerMagic;

// A pill-shaped on/off switch, drawn like the Windows version's.
internal sealed class SwitchButton : ToggleButton
{
    private static readonly System.Drawing.Color KnobColor = System.Drawing.Color.FromArgb(0xF3, 0xF0, 0xEA);

    private const double Dimmed = 0.6;

    private static readonly Look On = Look.Create(Palette.Accent, Palette.Accent);
    private static readonly Look Off = Look.Create(Palette.Surface2, Palette.Line);
    private static readonly Look DimOn = Look.Create(Palette.Accent, Palette.Accent, Dimmed);
    private static readonly Look DimOff = Look.Create(Palette.Surface2, Palette.Line, Dimmed);
    private static readonly ImmutablePen FocusPen =
        new(new ImmutableSolidColorBrush(Tokens.WithAlpha(Palette.Accent, 160)), 1.5, new ImmutableDashStyle([1, 1], 0));

    private sealed record Look(IBrush Track, ImmutablePen Border, IBrush Knob)
    {
        public static Look Create(System.Drawing.Color track, System.Drawing.Color border, double dim = 0) => new(
            Tokens.Blend(track, Palette.Muted, dim),
            new ImmutablePen(Tokens.Blend(border, Palette.Muted, dim)),
            Tokens.Blend(KnobColor, Palette.Muted, dim));
    }

    static SwitchButton() =>
        AffectsRender<SwitchButton>(IsCheckedProperty, IsFocusedProperty, IsEffectivelyEnabledProperty);

    public SwitchButton()
    {
        Width = 40;
        Height = 22;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public override void Render(DrawingContext context)
    {
        bool on = IsChecked == true;
        var look = (on, IsEffectivelyEnabled) switch
        {
            (true, true) => On,
            (false, true) => Off,
            (true, false) => DimOn,
            (false, false) => DimOff,
        };

        var pill = new RoundedRect(new Rect(0.5, 0.5, Width - 1, Height - 1), (Height - 1) / 2);
        context.DrawRectangle(look.Track, look.Border, pill);

        double knob = (Height - 6) / 2;
        context.DrawEllipse(look.Knob, null, new Point(on ? Width - 3 - knob : 3 + knob, 3 + knob), knob, knob);

        if (IsFocused)
            context.DrawRectangle(null, FocusPen, pill);
    }
}
