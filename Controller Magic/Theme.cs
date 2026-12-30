using System.Collections.Concurrent;

namespace ControllerMagic
{
    // What the app's look needs on Windows alone; its colours are in Palette, shared with Linux.
    internal static class Theme
    {
        // Settings window layout, in unscaled pixels.
        public const int NavWidth = 192;
        public const int NavItemHeight = 36;
        public const int NavPadding = 8;

        public static readonly Font UiFont =new("Segoe UI", 9.5f, FontStyle.Regular);
        public static readonly Font UiFontBold = new("Segoe UI Semibold", 9.5f, FontStyle.Regular);
        public static readonly Font BodyFont = new("Segoe UI", 8.5f, FontStyle.Regular);
        public static readonly Font CaptionFont = new("Segoe UI Semibold", 7.75f, FontStyle.Regular);
        public static readonly Font MonoFont = new("Consolas", 8.75f, FontStyle.Regular);
        public static readonly Font EmojiFont = new("Segoe UI Emoji", 10f, FontStyle.Regular);
        public static readonly Font GlyphFont = new("Segoe UI", 9f, FontStyle.Regular);
        public static readonly Font ChipFont = new("Consolas", 8.25f, FontStyle.Regular);

        // Segoe MDL2 Assets/Fluent Icons - Windows' own icon glyph font, bundled since Windows 10.
        // Single-color line-style glyphs at a small size read as "icon", not "text", which is what
        // the tray menu's item icons want without needing to ship or hand-draw bitmap assets.
        public static readonly Font IconFont = new("Segoe MDL2 Assets", 10f, FontStyle.Regular);

        // Fluent Icons ships with Windows 11 only; MDL2 has the same code points on Windows 10.
        public static readonly Font NavIconFont = new(
            FontFamily.Families.Any(family => family.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets",
            11f, FontStyle.Regular);

        // Properties.Resources.Controller deserializes a brand-new native icon (a real GDI/USER
        // handle) from the embedded .resx data on every access - it's a resource *getter*, not a
        // cached singleton. Form.Icon doesn't take ownership of what's assigned to it either, so
        // every place that used to read the resource directly (the tray icon once at startup, but
        // also SettingsForm's window icon on every single Settings open) was leaking one native
        // icon handle per access, with nothing left to ever dispose it. Loading it once here and
        // sharing that one instance for the app's lifetime - the same pattern already used for the
        // fonts above - fixes that at the root instead of chasing down a Dispose() call per site.
        public static readonly Icon AppIcon = ControllerMagic.Properties.Resources.Controller;

        private static readonly ConcurrentDictionary<(Font Basis, int Dpi), Font> ScaledFonts = new();

        // The font at the size a screen of that DPI shows it. In pixels, as a size in points follows the DPI of the
        // screen the app started on, whichever screen the window is on. Shared, so never disposed.
        public static Font At(Font font, int dpi) => ScaledFonts.GetOrAdd(
            (font, dpi),
            static wanted => new Font(
                wanted.Basis.FontFamily, wanted.Basis.SizeInPoints * wanted.Dpi / 72f, wanted.Basis.Style, GraphicsUnit.Pixel));
    }
}
