namespace ControllerMagic;

// Single source of truth for the app's "instrument panel" identity: warm amber accent
// (calibration dials, VU meters) on a graphite-blue ground. Deliberately not theme-adaptive - the
// app has always rendered dark regardless of the desktop's theme, matching most gaming-adjacent
// tray tools. Shared, so the Windows and Linux windows look the same.
internal static class Palette
{
    public static readonly Color Bg = Color.FromArgb(0x14, 0x16, 0x1A);
    public static readonly Color Surface = Color.FromArgb(0x1B, 0x1E, 0x24);
    public static readonly Color Surface2 = Color.FromArgb(0x22, 0x26, 0x2D);
    public static readonly Color Line = Color.FromArgb(0x2C, 0x30, 0x38);
    public static readonly Color Ink = Color.FromArgb(0xE8, 0xEA, 0xED);
    public static readonly Color Muted = Color.FromArgb(0x86, 0x8F, 0xA0);
    public static readonly Color Accent = Color.FromArgb(0xE8, 0xA3, 0x3D);
    public static readonly Color Good = Color.FromArgb(0x5F, 0xB8, 0x8A);
    public static readonly Color TitlebarBg = Color.FromArgb(0x17, 0x19, 0x1E);

    // Accent at about 14% over Surface: the selected navigation item's fill, readable with Ink on top.
    public static readonly Color NavSelected = Color.FromArgb(0x38, 0x31, 0x28);
}
