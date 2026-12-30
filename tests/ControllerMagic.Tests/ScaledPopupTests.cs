using System.Drawing;
using Xunit;

namespace ControllerMagic.Tests;

// The sound popup and the tray menu's icons on screens with another scale.
public sealed class ScaledPopupTests
{
    [Theory]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void TheSoundPopup_ScalesWithItsScreen(int dpi)
    {
        using var toast = new SoundToast();
        var work = new Rectangle(0, 0, 3840, 2080);
        var message = SoundMessage.ForOutput(null);
        var at96 = toast.Arrange(message, 96, work);

        var scaled = toast.Arrange(message, dpi, work);

        float scale = dpi / 96f;
        Assert.Equal((int)Math.Round(ToastLook.Height * scale), scaled.Height);
        Assert.InRange(scaled.Width, at96.Width * scale * 0.9f, at96.Width * scale * 1.1f);
        Assert.Equal((int)Math.Round(ToastLook.BottomMargin * scale), work.Bottom - scaled.Bottom);
    }

    // Drawn too large for its bitmap, a glyph would be cut at the edges.
    [Theory]
    [InlineData(96, 16)]
    [InlineData(144, 24)]
    [InlineData(192, 32)]
    public void AMenuIcon_IsDrawnAtTheScreensSize_AndWhole(int dpi, int side)
    {
        using var icon = TrayApplicationContext.CreateMenuIcon('\uE713', dpi);

        Assert.Equal(new Size(side, side), icon.Size);
        var drawn = (from y in Enumerable.Range(0, side) from x in Enumerable.Range(0, side) where icon.GetPixel(x, y).A > 0 select new Point(x, y)).ToList();
        Assert.InRange(drawn.Max(p => p.X) - drawn.Min(p => p.X) + 1, side / 2, side - 1);
        Assert.InRange(drawn.Max(p => p.Y) - drawn.Min(p => p.Y) + 1, side / 2, side - 1);
    }
}
