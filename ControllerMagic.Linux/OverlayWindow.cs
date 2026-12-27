using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ControllerMagic;

// A window that floats over every other one and takes neither clicks nor the focus: what the user types
// or clicks lands in the app underneath.
internal abstract class OverlayWindow : Window
{
    private readonly IOverlayScreen _screen;

    protected OverlayWindow(IOverlayScreen screen, string title, Size size)
    {
        _screen = screen;
        Title = title;
        (Width, Height) = size;
        CanResize = false;
        Focusable = false;
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        // On a desktop that can't show what is behind a window.
        TransparencyBackgroundFallback = Brushes.Black;
        Foreground = Tokens.Ink;
        FontFamily = Tokens.UiFont;
        FontSize = Tokens.UiFontSize;
        screen.Float(this);
    }

    protected override Type StyleKeyOverride => typeof(Window);

    // Shows it on top, in the middle of the screen with that name or that far above its bottom. Without a
    // name, the cursor's position decides.
    protected void ShowOnScreen(string? name, double? aboveBottom = null)
    {
        var screen = (name is null ? null : Screens.All.FirstOrDefault(candidate => candidate.DisplayName == name))
            ?? Screens.ScreenFromPoint(_screen.CursorPosition) ?? Screens.Primary ?? Screens.All[0];
        var place = screen.WorkingArea.CenterRect(new PixelRect(PixelSize.FromSize(new Size(Width, Height), screen.Scaling)));
        Position = aboveBottom is { } margin
            ? place.Position.WithY(screen.WorkingArea.Bottom - (int)(margin * screen.Scaling) - place.Height)
            : place.Position;
        Show();
        _screen.BringToFront(this);
    }
}
