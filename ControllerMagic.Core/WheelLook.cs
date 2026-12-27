namespace ControllerMagic;

// How the keyboard wheel looks, shared by the Windows and Linux windows that draw it. Sizes are in
// pixels, which only the Linux window scales with the screen; font sizes are in points.
internal static class WheelLook
{
    public const int WindowSize = 600;

    // How far right of and below the wheel's middle the legend ends.
    public const int LegendEdge = 230;
    public const float LegendFontSize = 12f;

    // The legend's background: dark enough to read it over anything, with the desktop still showing through.
    public const int LegendSidePadding = 10;
    public const int LegendTopPadding = 6;
    public const float LegendCorner = 10f;
    public static readonly Color LegendBackground = Color.FromArgb(180, Palette.Bg);

    public const float TileFontSize = 16f;
    public const float TileOutline = 1.5f;

    // The typed letter, shown large in the middle.
    public const int EchoSize = 200;
    public const float EchoLetterSize = 120f;
    public const float EchoOutline = 8f;

    private static readonly Color HotTile = Color.FromArgb(220, Palette.Accent);
    private static readonly Color NormalTile = Color.FromArgb(190, Palette.Surface);

    // One string per tile, built once instead of per tile per frame; null for an empty slot.
    private static readonly string?[,,] Labels = BuildLabels();

    public static string? Label(int layer, int sector, int slot) => Labels[layer, sector, slot];

    // A tile's colour when lit this far, as it looks over black.
    public static Color TileColour(float level)
    {
        float alpha = float.Lerp(NormalTile.A, HotTile.A, level) / 255;
        int Channel(byte from, byte to) => (int)MathF.Round(float.Lerp(from, to, level) * alpha);
        return Color.FromArgb(
            Channel(NormalTile.R, HotTile.R), Channel(NormalTile.G, HotTile.G), Channel(NormalTile.B, HotTile.B));
    }

    private static string?[,,] BuildLabels()
    {
        var layout = Daisywheel.Layout;
        var labels = new string?[layout.GetLength(0), layout.GetLength(1), layout.GetLength(2)];
        for (int layer = 0; layer < labels.GetLength(0); layer++)
            for (int sector = 0; sector < labels.GetLength(1); sector++)
                for (int slot = 0; slot < labels.GetLength(2); slot++)
                    if (layout[layer, sector, slot] is { Key: not VirtualKey.None } entry)
                        labels[layer, sector, slot] = entry.Display.ToString();
        return labels;
    }
}
