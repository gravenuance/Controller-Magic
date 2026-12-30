namespace ControllerMagic;

// How tall the Settings window's page area is.
internal static class SettingsWindowFit
{
    // As tall as the tallest page, or as much of that as the screen has room for.
    public static int BodyHeight(int tallestContent, int chromeHeight, int workAreaHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tallestContent);
        ArgumentOutOfRangeException.ThrowIfNegative(chromeHeight);

        return Math.Min(tallestContent, Math.Max(0, workAreaHeight - chromeHeight));
    }
}
