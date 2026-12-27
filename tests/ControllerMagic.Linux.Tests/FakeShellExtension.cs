namespace ControllerMagic.Tests;

// Without anything set, a desktop without the extension.
internal sealed class FakeShellExtension : IShellExtension
{
    public FocusedWindow? Focus { get; set; }

    public CursorPlace? Place { get; set; }

    public Dictionary<nint, bool>? Minimized { get; set; }

    public List<(nint Window, int Monitor)> Moves { get; } = [];

    public CursorPlace? Cursor() => Place;

    public IReadOnlyDictionary<nint, bool>? Windows() => Minimized;

    public void MoveToMonitor(nint window, int monitor) => Moves.Add((window, monitor));
}
