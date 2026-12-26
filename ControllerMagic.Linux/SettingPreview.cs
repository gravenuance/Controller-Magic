using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ControllerMagic;

// The small drawing next to a slider that shows what its value means: a response curve, or a dial for
// a radius. A screen reader already gets the value from the slider, so it is left out there.
internal sealed class SettingPreview : Control
{
    public static readonly StyledProperty<Func<double, double>?> CurveProperty =
        AvaloniaProperty.Register<SettingPreview, Func<double, double>?>(nameof(Curve));
    public static readonly StyledProperty<double?> GaugeProperty =
        AvaloniaProperty.Register<SettingPreview, double?>(nameof(Gauge));

    private const int CurveSteps = 40;
    private const double Padding = 4;

    private static readonly ImmutablePen BorderPen = new(Tokens.Line);
    private static readonly ImmutablePen GridPen = new(new ImmutableSolidColorBrush(Color.FromArgb(28, 255, 255, 255)));
    private static readonly ImmutablePen CurvePen = new(Tokens.Accent, 1.6, lineJoin: PenLineJoin.Round);
    private static readonly ImmutablePen RingPen = new(new ImmutableSolidColorBrush(Color.FromArgb(46, 255, 255, 255)));
    private static readonly ImmutableSolidColorBrush DialFill = new(Tokens.WithAlpha(Palette.Accent, 217));

    static SettingPreview() => AffectsRender<SettingPreview>(CurveProperty, GaugeProperty);

    public Func<double, double>? Curve
    {
        get => GetValue(CurveProperty);
        set => SetValue(CurveProperty, value);
    }

    public double? Gauge
    {
        get => GetValue(GaugeProperty);
        set => SetValue(GaugeProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Curve is null && Gauge is null)
            return;

        context.DrawRectangle(Tokens.Surface2, BorderPen, new Rect(Bounds.Size).Deflate(0.5));
        if (Curve is { } curve)
            DrawCurve(context, curve);
        else if (Gauge is { } fraction)
            DrawGauge(context, fraction);
    }

    private void DrawCurve(DrawingContext context, Func<double, double> curve)
    {
        double width = Bounds.Width, height = Bounds.Height;
        for (int i = 1; i < 3; i++)
        {
            double y = Math.Floor(height / 3 * i) + 0.5;
            context.DrawLine(GridPen, new Point(Padding, y), new Point(width - Padding, y));
        }

        Point At(double t) => new(
            Padding + t * (width - Padding * 2),
            height - Padding - Math.Clamp(curve(t), 0, 1) * (height - Padding * 2));

        var points = Enumerable.Range(0, CurveSteps + 1).Select(i => At(i / (double)CurveSteps)).ToList();
        context.DrawGeometry(null, CurvePen, new PolylineGeometry(points, isFilled: false));
        context.DrawEllipse(Tokens.Accent, null, points[^1], 2, 2);
    }

    private void DrawGauge(DrawingContext context, double fraction)
    {
        var centre = new Rect(Bounds.Size).Center;
        double outer = Bounds.Height / 2 - 3;
        context.DrawEllipse(null, RingPen, centre, outer, outer);
        double inner = Math.Max(outer * Math.Clamp(fraction, 0, 1), 1.4);
        context.DrawEllipse(DialFill, null, centre, inner, inner);
    }
}
