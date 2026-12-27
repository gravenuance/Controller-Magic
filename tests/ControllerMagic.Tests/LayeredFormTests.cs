using System.Drawing;
using Xunit;

namespace ControllerMagic.Tests;

public class LayeredFormTests
{
    private sealed class Square() : LayeredForm(200)
    {
        public bool Fill(Color colour, double opacity = 1)
        {
            Canvas.Clear(colour);
            return Present(opacity);
        }
    }

    // The first frame is put on the window before it is shown.
    [Fact]
    public void AWindowThatIsNotShownYet_TakesItsPicture()
    {
        using var window = new Square();

        Assert.True(window.Fill(Color.FromArgb(100, Color.Red)));
        Assert.True(window.Fill(Color.Red, opacity: 0.5));
        Assert.False(window.Visible);
        Assert.Equal(new Size(200, 200), window.Size);
    }

    // What the class says must stay unset: Windows then refuses the picture, and the window says so.
    [Fact]
    public void AWindowThatUsesOpacity_IsRefused()
    {
        using var window = new Square { Opacity = 0.5 };

        Assert.False(window.Fill(Color.Red));
    }
}
