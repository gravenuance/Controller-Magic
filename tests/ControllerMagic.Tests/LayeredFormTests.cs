using System.Drawing;
using System.Runtime.InteropServices;
using Xunit;

namespace ControllerMagic.Tests;

public class LayeredFormTests
{
    private const int WM_GETDPISCALEDSIZE = 0x02E4;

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

    // Windows no longer stretches it on a scaled screen, so it sizes and scales its own picture.
    [Theory]
    [InlineData(120, 250)]
    [InlineData(192, 400)]
    [InlineData(96, 200)]
    public void ForAScaledScreen_ItGrowsAndStillTakesItsPicture(int dpi, int side)
    {
        using var window = new Square();

        window.ScaleTo(144);
        window.ScaleTo(dpi);

        Assert.Equal(new Size(side, side), window.Size);
        Assert.True(window.Fill(Color.Red));
    }

    // What the class says must stay unset: Windows then refuses the picture, and the window says so.
    [Fact]
    public void AWindowThatUsesOpacity_IsRefused()
    {
        using var window = new Square { Opacity = 0.5 };

        Assert.False(window.Fill(Color.Red));
    }

    // Its picture has a fixed size, so a window that shrank would cut it off, and one that grew would shift it.
    [Fact]
    public void MovingToAScreenWithAnotherScaling_KeepsTheWindowsSize()
    {
        // The mode in which WinForms itself would answer with another size.
        using var window = new Square { AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font };

        var size = new Size(133, 133);
        nint handled = SendMessage(window.Handle, WM_GETDPISCALEDSIZE, window.DeviceDpi * 2 / 3, ref size);

        Assert.Equal(1, handled);
        Assert.Equal(new Size(200, 200), size);
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint window, int message, nint wParam, ref Size size);
}
