using Avalonia;
using Avalonia.Controls;

namespace ControllerMagic.Tests;

internal sealed class FakeOverlayScreen : IOverlayScreen
{
    public PixelPoint CursorPosition { get; set; }

    // Each window with whether it was already on the screen then.
    public List<(Window Window, bool Shown)> Floated { get; } = [];

    public List<(Window Window, bool Shown)> InFront { get; } = [];

    public void Float(Window window) => Floated.Add((window, window.IsVisible));

    public void BringToFront(Window window) => InFront.Add((window, window.IsVisible));

    public void Dispose()
    {
    }
}
