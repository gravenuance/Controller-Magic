using System.Drawing;
using Xunit;

namespace ControllerMagic.Tests;

public class Win32ForegroundWindowTests
{
    private const long WS_POPUP = 0x80000000;
    private const long WS_MAXIMIZE = 0x01000000;
    private const long WS_CAPTION = 0x00C00000;
    private const long WS_BORDER = 0x00800000;
    private const long WS_THICKFRAME = 0x00040000;

    // A second screen, to the left of the main one.
    private static readonly Rectangle Screen = new(-2560, 0, 2560, 1440);

    // Where no taskbar takes room, a maximized window's visible frame is exactly the screen.
    [Fact]
    public void AMaximizedWindowWithACaption_IsNotFullscreen()
    {
        Assert.False(Win32ForegroundWindow.IsFullscreen(Screen, Screen, maximized: true, WS_MAXIMIZE | WS_CAPTION | WS_THICKFRAME));
    }

    [Theory]
    // A borderless game.
    [InlineData(false, WS_POPUP)]
    [InlineData(true, WS_POPUP | WS_MAXIMIZE)]
    // A browser in full screen drops its caption and sizing frame, and stays maximized if it was.
    [InlineData(false, 0)]
    [InlineData(true, WS_MAXIMIZE)]
    // A one pixel border is only half of the caption's bits.
    [InlineData(true, WS_POPUP | WS_MAXIMIZE | WS_BORDER)]
    // A window placed over the whole screen without being maximized.
    [InlineData(false, WS_CAPTION | WS_THICKFRAME)]
    public void AWindowOverTheWholeScreen_IsFullscreen(bool maximized, long style)
    {
        Assert.True(Win32ForegroundWindow.IsFullscreen(Screen, Screen, maximized, style));
    }

    [Fact]
    public void AWindowThatStopsShortOfTheScreen_IsNotFullscreen()
    {
        Assert.False(Win32ForegroundWindow.IsFullscreen(new Rectangle(-2560, 0, 2560, 1392), Screen, maximized: false, WS_POPUP));
    }
}
