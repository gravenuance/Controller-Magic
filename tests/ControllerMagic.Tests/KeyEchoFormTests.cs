using System.Drawing;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

public class KeyEchoFormTests
{
    // At 96 DPI a 120 px Segoe UI capital is 84 px high (cap height 1434 of 2048 units) and its outline adds 8;
    // 350 ms into the fade the letter is at 0.625 of its size, its outline still 8.
    [Theory]
    [InlineData(144, 300, 138, 91)]
    [InlineData(192, 400, 184, 121)]
    public void TheEchoedLetter_IsCentredAndWholeOnAScaledScreen(int dpi, int side, int fullHeight, int laterHeight)
    {
        var clock = new FakeTimeProvider();
        using var echo = new KeyEchoForm(clock);
        echo.ScaleTo(dpi);

        // Off every screen, as it is really shown.
        echo.Echo('w', new Point(-20000, -20000));
        var full = Letter(echo);
        clock.Advance(TimeSpan.FromMilliseconds(350));
        echo.ApplyFrame();
        var later = Letter(echo);

        AssertCentredAndWhole(full, side, fullHeight);
        AssertCentredAndWhole(later, side, laterHeight);
    }

    private static void AssertCentredAndWhole(Rectangle ink, int side, int height)
    {
        Assert.True(ink.Left > 0 && ink.Top > 0 && ink.Right < side && ink.Bottom < side, $"cut off: {ink} in {side}");
        Assert.InRange(ink.Height, height - 4, height + 4);
        Assert.InRange(ink.Left + ink.Width / 2, side / 2 - side / 50, side / 2 + side / 50);
        // A capital sits a little below the middle of its line.
        Assert.InRange(ink.Top + ink.Height / 2, side / 2 - side / 50, side / 2 + side / 20);
    }

    // Around the letter and its outline, without the faint edge of either.
    private static Rectangle Letter(KeyEchoForm echo)
    {
        using var picture = echo.Snapshot();
        return Ink.Bounds(picture, alphaAbove: 127);
    }
}
