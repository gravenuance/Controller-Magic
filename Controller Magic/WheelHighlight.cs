namespace ControllerMagic;

// Everything the keyboard overlay's picture depends on, apart from how far each tile has faded.
internal readonly record struct OverlayFrame(bool KeyboardMode, int Layer, int Sector, int Slot)
{
    public static OverlayFrame Of(ControllerPoller poller) =>
        new(poller.KeyboardMode, poller.KeyboardLayer, poller.CurrentSector, poller.SlotIndex);
}

// Where the wheel's tiles sit, shared by painting and by working out what a change redraws.
internal static class WheelTiles
{
    public const int Sectors = 8;
    public const int Slots = 4;

    private const float TileSize = 40f;
    private const float BaseRadius = 120f; // a bit farther out
    private const float RingGap = 4f;

    // Room around a tile for its outline and antialiased edge.
    private const int Margin = 3;

    public static RectangleF Bounds(int sector, int slot, float cx, float cy)
    {
        double angleRad = (90.0 + sector * 45.0) * Math.PI / 180.0;

        float inner = BaseRadius + slot * (TileSize + RingGap);
        float outer = inner + TileSize;
        float midR = (inner + outer) / 2f;

        float x = cx + (float)(midR * Math.Cos(angleRad));
        float y = cy - (float)(midR * Math.Sin(angleRad));

        return new RectangleF(x - TileSize / 2f, y - TileSize / 2f, TileSize, TileSize);
    }

    // The whole pixels that redrawing a tile can touch.
    public static Rectangle PaintArea(int sector, int slot, float cx, float cy)
    {
        var tile = Bounds(sector, slot, cx, cy);
        return Rectangle.FromLTRB(
            (int)Math.Floor(tile.Left) - Margin,
            (int)Math.Floor(tile.Top) - Margin,
            (int)Math.Ceiling(tile.Right) + Margin,
            (int)Math.Ceiling(tile.Bottom) + Margin);
    }
}

// How brightly each tile is lit: the selected one lights up quickly and the one it left fades out
// slower, so moving around the wheel reads as one motion. UI thread only.
internal sealed class WheelHighlight(TimeProvider clock)
{
    internal static readonly TimeSpan FadeIn = TimeSpan.FromMilliseconds(60);
    internal static readonly TimeSpan FadeOut = TimeSpan.FromMilliseconds(180);

    private readonly float[,] _levels = new float[WheelTiles.Sectors, WheelTiles.Slots];
    private readonly List<Rectangle> _changed = [];
    private long _advancedAt = clock.GetTimestamp();

    public OverlayFrame Frame { get; private set; }

    // 0 is unlit, 1 fully lit.
    public float Level(int sector, int slot) => _levels[sector, slot];

    // A newly opened wheel starts dark: the poller may still hold the selection it closed with.
    public void Reset(OverlayFrame frame)
    {
        Frame = frame;
        _advancedAt = clock.GetTimestamp();
        Array.Clear(_levels);
    }

    // Moves every tile towards the frame's selection and returns what to redraw: null for the whole
    // window, else the tiles that changed. Repainting the layered overlay is costly, so a wheel at
    // rest returns none. The list is reused by the next call.
    public IReadOnlyList<Rectangle>? Advance(OverlayFrame frame, float cx, float cy)
    {
        bool wholeWindow = frame.KeyboardMode != Frame.KeyboardMode || frame.Layer != Frame.Layer;
        var elapsed = clock.GetElapsedTime(_advancedAt);
        _advancedAt = clock.GetTimestamp();
        Frame = frame;

        float rise = (float)(elapsed / FadeIn);
        float fall = (float)(elapsed / FadeOut);
        _changed.Clear();
        for (int sector = 0; sector < WheelTiles.Sectors; sector++)
        {
            for (int slot = 0; slot < WheelTiles.Slots; slot++)
            {
                float before = _levels[sector, slot];
                bool selected = sector == frame.Sector && slot == frame.Slot;
                float after = selected ? Math.Min(1, before + rise) : Math.Max(0, before - fall);
                if (after == before)
                    continue;

                _levels[sector, slot] = after;
                _changed.Add(WheelTiles.PaintArea(sector, slot, cx, cy));
            }
        }

        return wholeWindow ? null : _changed;
    }
}
