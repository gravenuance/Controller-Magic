using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace ControllerMagic;

// Draws the keyboard wheel onto a transparent canvas, in the amber instrument-panel palette used everywhere else.
internal sealed class WheelPainter : IDisposable
{
    private const string Legend = "X = ⌫   Y = ␣   B = .";
    private const float Middle = WheelLook.WindowSize / 2f;

    private static readonly Rectangle Everything = new(0, 0, WheelLook.WindowSize, WheelLook.WindowSize);

    private readonly SolidBrush _textBrush = new(Palette.Ink);
    private readonly SolidBrush _tileBrush = new(Palette.Surface); // recoloured for each tile
    private readonly SolidBrush _legendBrush = new(WheelLook.LegendBackground);
    private readonly Pen _pen = new(Palette.Accent, WheelLook.TileOutline);
    private readonly Font _tileFont = new("Segoe UI", WheelLook.TileFontSize, FontStyle.Bold);
    private readonly Font _legendFont = new("Segoe UI", WheelLook.LegendFontSize, FontStyle.Regular);
    private readonly StringFormat _centred = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
    private RectangleF? _legendText;

    // Redraws the given areas, or everything for null.
    public void Draw(Graphics g, WheelHighlight highlight, IReadOnlyList<Rectangle>? areas)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // ClearType needs to know the colour behind the text, which a transparent canvas doesn't have.
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        foreach (var area in areas ?? [Everything])
        {
            g.SetClip(area);
            g.Clear(Color.Transparent);
            if (highlight.Frame.KeyboardMode)
                DrawArea(g, highlight, area);
        }

        g.ResetClip();
    }

    // The legend's background; its text ends where WheelLook says.
    public RectangleF LegendBounds(Graphics g) =>
        RectangleF.Inflate(LegendText(g), WheelLook.LegendSidePadding, WheelLook.LegendTopPadding);

    public void Dispose()
    {
        _textBrush.Dispose();
        _tileBrush.Dispose();
        _legendBrush.Dispose();
        _pen.Dispose();
        _tileFont.Dispose();
        _legendFont.Dispose();
        _centred.Dispose();
    }

    private void DrawArea(Graphics g, WheelHighlight highlight, Rectangle area)
    {
        for (int sector = 0; sector < WheelTiles.Sectors; sector++)
        {
            for (int slot = 0; slot < WheelTiles.Slots; slot++)
            {
                string? label = WheelLook.Label(highlight.Frame.Layer, sector, slot);
                if (label is null || !area.IntersectsWith(WheelTiles.PaintArea(sector, slot, Middle, Middle)))
                    continue;

                var tile = WheelTiles.Bounds(sector, slot, Middle, Middle);
                _tileBrush.Color = WheelLook.TileColour(highlight.Level(sector, slot));
                g.FillEllipse(_tileBrush, tile);
                g.DrawEllipse(_pen, tile);
                g.DrawString(label, _tileFont, _textBrush, tile, _centred);
            }
        }

        var legend = LegendBounds(g);
        if (!legend.IntersectsWith(area))
            return;

        using var background = new GraphicsPath();
        background.AddRoundedRectangle(legend, new SizeF(2 * WheelLook.LegendCorner, 2 * WheelLook.LegendCorner));
        g.FillPath(_legendBrush, background);
        g.DrawString(Legend, _legendFont, _textBrush, LegendText(g).Location);
    }

    private RectangleF LegendText(Graphics g)
    {
        if (_legendText is not { } text)
        {
            var size = g.MeasureString(Legend, _legendFont);
            const float end = Middle + WheelLook.LegendEdge;
            _legendText = text = new RectangleF(new PointF(end - size.Width, end - size.Height), size);
        }

        return text;
    }
}
