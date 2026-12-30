using System.Drawing;
using System.Drawing.Imaging;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

public sealed class WheelPainterTests : IDisposable
{
    private const float Middle = WheelLook.WindowSize / 2f;
    private static readonly OverlayFrame Open = new(KeyboardMode: true, Layer: 0, Sector: 1, Slot: 0);

    private readonly FakeTimeProvider _clock = new();
    private readonly WheelPainter _painter = new();
    private readonly Bitmap _picture = new(WheelLook.WindowSize, WheelLook.WindowSize, PixelFormat.Format32bppPArgb);
    private readonly Graphics _canvas;
    private readonly WheelHighlight _highlight;

    public WheelPainterTests()
    {
        _canvas = Graphics.FromImage(_picture);
        _highlight = new WheelHighlight(_clock);
        _highlight.Reset(Open);
    }

    public void Dispose()
    {
        _canvas.Dispose();
        _picture.Dispose();
        _painter.Dispose();
    }

    private static IEnumerable<Point> PixelsOf(Rectangle area) =>
        from y in Enumerable.Range(area.Top, area.Height) from x in Enumerable.Range(area.Left, area.Width) select new Point(x, y);

    // Without a smooth edge every pixel is either there or gone.
    [Fact]
    public void ATilesEdge_FadesIntoTheDesktop()
    {
        _painter.Draw(_canvas, _highlight, areas: null);

        var alphas = PixelsOf(WheelTiles.PaintArea(0, 0, Middle, Middle)).Select(at => _picture.GetPixel(at.X, at.Y).A).ToList();

        Assert.InRange(alphas.Count(alpha => alpha is > 20 and < 235), 40, 400);
        Assert.Contains((byte)0, alphas);
        Assert.Contains((byte)255, alphas);
    }

    [Fact]
    public void TheLegend_HasASemiTransparentBackground_WithRoundedCorners()
    {
        _painter.Draw(_canvas, _highlight, areas: null);
        var legend = Rectangle.Round(_painter.LegendBounds(_canvas));

        var beside = _picture.GetPixel(legend.Left + 4, legend.Top + legend.Height / 2);

        Assert.Equal(WheelLook.LegendBackground.A, beside.A);
        Assert.InRange(beside.R, WheelLook.LegendBackground.R - 1, WheelLook.LegendBackground.R + 1);
        Assert.Equal(0, _picture.GetPixel(legend.Left, legend.Top).A);
        Assert.Equal(0, _picture.GetPixel(legend.Left - 3, legend.Top + legend.Height / 2).A);
    }

    [Fact]
    public void TheLegendsBackground_IsInsideTheWindow_AndCoversNoKey()
    {
        var legend = Rectangle.Ceiling(_painter.LegendBounds(_canvas));

        Assert.True(new Rectangle(Point.Empty, _picture.Size).Contains(legend), $"{legend}");
        for (int layer = 0; layer < Daisywheel.Layout.GetLength(0); layer++)
        for (int sector = 0; sector < WheelTiles.Sectors; sector++)
        for (int slot = 0; slot < WheelTiles.Slots; slot++)
        {
            if (WheelLook.Label(layer, sector, slot) is { } key)
                Assert.False(legend.IntersectsWith(WheelTiles.PaintArea(sector, slot, Middle, Middle)), $"covers {key}");
        }
    }

    // Every redraw covers only what changed, so nothing of it may be left behind or drawn twice, on a scaled
    // screen too.
    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void RedrawingWhatChanged_GivesTheSamePictureAsDrawingItAll(int dpi)
    {
        int side = WheelLook.WindowSize * dpi / 96;
        using var parts = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
        parts.SetResolution(96, 96);
        using var partsCanvas = Graphics.FromImage(parts);
        partsCanvas.ScaleTransform(dpi / 96f, dpi / 96f);
        _painter.Draw(partsCanvas, _highlight, areas: null);
        foreach (var frame in new[] { Open, Open with { Slot = 1 }, Open with { Slot = 2 } })
        {
            _clock.Advance(TimeSpan.FromMilliseconds(45));
            var changed = _highlight.Advance(frame, Middle, Middle);
            Assert.NotNull(changed);
            Assert.NotEmpty(changed);
            _painter.Draw(partsCanvas, _highlight, changed);
        }

        using var whole = new Bitmap(side, side, PixelFormat.Format32bppPArgb);
        whole.SetResolution(96, 96);
        using (var canvas = Graphics.FromImage(whole))
        {
            canvas.ScaleTransform(dpi / 96f, dpi / 96f);
            _painter.Draw(canvas, _highlight, areas: null);
        }

        Assert.DoesNotContain(PixelsOf(new Rectangle(Point.Empty, whole.Size)), at => parts.GetPixel(at.X, at.Y) != whole.GetPixel(at.X, at.Y));
    }

    [Fact]
    public void AWheelThatIsClosing_IsCleared()
    {
        _painter.Draw(_canvas, _highlight, areas: null);
        _highlight.Reset(Open with { KeyboardMode = false });

        _painter.Draw(_canvas, _highlight, areas: null);

        Assert.DoesNotContain(PixelsOf(new Rectangle(Point.Empty, _picture.Size)), at => _picture.GetPixel(at.X, at.Y).A != 0);
    }
}
