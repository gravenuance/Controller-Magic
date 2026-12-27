using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace ControllerMagic;

// The keyboard wheel in the middle of the cursor's screen, while keyboard mode is on.
internal sealed class KeyboardWheelWindow : OverlayWindow
{
    private const float Middle = WheelLook.WindowSize / 2f;
    private const double LegendFontSize = WheelLook.LegendFontSize * 96 / 72;

    private readonly Func<OverlayFrame> _current;
    private readonly WheelHighlight _highlight;
    private readonly KeyEcho _echo;
    private readonly WheelTile[,] _tiles = new WheelTile[WheelTiles.Sectors, WheelTiles.Slots];

    // Runs only while the wheel is shown, to follow the selection and its fades.
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };

    public KeyboardWheelWindow(IOverlayScreen screen, Func<OverlayFrame> current, TimeProvider clock)
        : base(screen, "Controller Magic keyboard", new Size(WheelLook.WindowSize, WheelLook.WindowSize))
    {
        _current = current;
        _highlight = new WheelHighlight(clock);
        _echo = new KeyEcho(clock) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _timer.Tick += (_, _) => Follow();

        var tiles = new Canvas();
        for (int sector = 0; sector < WheelTiles.Sectors; sector++)
        {
            for (int slot = 0; slot < WheelTiles.Slots; slot++)
            {
                var bounds = WheelTiles.Bounds(sector, slot, Middle, Middle);
                var tile = _tiles[sector, slot] = new WheelTile { Width = bounds.Width, Height = bounds.Height };
                Canvas.SetLeft(tile, bounds.Left);
                Canvas.SetTop(tile, bounds.Top);
                tiles.Children.Add(tile);
            }
        }

        Content = new Panel { Children = { tiles, CreateLegend(), _echo } };
    }

    public void ShowWheel(string? screenName)
    {
        _highlight.Reset(_current());
        UpdateTiles();
        _timer.Start();
        ShowOnScreen(screenName);
    }

    public void HideWheel()
    {
        _timer.Stop();
        _echo.Stop();
        Hide();
    }

    public void EchoKey(char letter)
    {
        if (IsVisible)
            _echo.Start(letter);
    }

    internal void Follow()
    {
        if (_highlight.Advance(_current(), Middle, Middle) is not { Count: 0 })
            UpdateTiles();
        _echo.Advance();
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }

    private void UpdateTiles()
    {
        for (int sector = 0; sector < WheelTiles.Sectors; sector++)
            for (int slot = 0; slot < WheelTiles.Slots; slot++)
                _tiles[sector, slot].Update(WheelLook.Label(_highlight.Frame.Layer, sector, slot), _highlight.Level(sector, slot));
    }

    // The Windows version's text at the same place, with icons for the letters that not every font has.
    private static Border CreateLegend()
    {
        static TextBlock Text(string text) => new() { Text = text, FontSize = LegendFontSize, VerticalAlignment = VerticalAlignment.Center };
        static Icon Symbol(string name, double size, double top) => new()
        {
            Data = ControllerMagic.Icon.Find(name), Width = size, Height = size, Margin = new Thickness(0, top, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };

        // Windows measures its text with some room at both ends.
        const double textRoom = 7;
        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, Middle - WheelLook.LegendEdge - WheelLook.LegendSidePadding, Middle - WheelLook.LegendEdge - WheelLook.LegendTopPadding - 1),
            Padding = new Thickness(WheelLook.LegendSidePadding + textRoom, WheelLook.LegendTopPadding),
            Background = Tokens.Brush(WheelLook.LegendBackground),
            CornerRadius = new CornerRadius(WheelLook.LegendCorner),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { Text("X = "), Symbol("Backspace", size: 21, top: 1), Text("   Y = "), Symbol("Space", size: 15, top: 9), Text("   B = .") },
            },
        };
    }
}
