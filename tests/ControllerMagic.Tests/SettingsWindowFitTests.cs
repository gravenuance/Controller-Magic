using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class SettingsWindowFitTests
{
    [Fact]
    public void BodyHeight_ContentFits_IsTheTallestPage() =>
        Assert.Equal(300, SettingsWindowFit.BodyHeight(tallestContent: 300, chromeHeight: 74, workAreaHeight: 1040));

    [Fact]
    public void BodyHeight_ContentExactlyFills_IsTheTallestPage() =>
        Assert.Equal(966, SettingsWindowFit.BodyHeight(tallestContent: 966, chromeHeight: 74, workAreaHeight: 1040));

    [Fact]
    public void BodyHeight_ContentTooTall_ShrinksToTheScreen() =>
        Assert.Equal(526, SettingsWindowFit.BodyHeight(tallestContent: 700, chromeHeight: 74, workAreaHeight: 600));

    [Fact]
    public void BodyHeight_ScreenShorterThanTheChrome_IsZero() =>
        Assert.Equal(0, SettingsWindowFit.BodyHeight(tallestContent: 300, chromeHeight: 74, workAreaHeight: 50));
}
