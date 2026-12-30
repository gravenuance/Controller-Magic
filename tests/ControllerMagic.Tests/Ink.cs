using System.Drawing;
using Xunit;

namespace ControllerMagic.Tests;

internal static class Ink
{
    // The smallest rectangle around the pixels more opaque than that; fails when there are none.
    public static Rectangle Bounds(Bitmap picture, int alphaAbove = 0)
    {
        var drawn = (from y in Enumerable.Range(0, picture.Height)
                     from x in Enumerable.Range(0, picture.Width)
                     where picture.GetPixel(x, y).A > alphaAbove
                     select new Point(x, y)).ToList();
        Assert.NotEmpty(drawn);
        return Rectangle.FromLTRB(drawn.Min(p => p.X), drawn.Min(p => p.Y), drawn.Max(p => p.X) + 1, drawn.Max(p => p.Y) + 1);
    }
}
