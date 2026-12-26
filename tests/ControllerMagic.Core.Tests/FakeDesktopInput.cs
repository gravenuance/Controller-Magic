namespace ControllerMagic.Tests;

// Records each batch; Reject makes the system drop the next ones, as Windows does for an elevated window.
internal sealed class FakeDesktopInput : IDesktopInput
{
    public List<InputEvent[]> Batches { get; } = [];

    public bool Reject { get; set; }

    public Point CursorPosition { get; set; }

    public Rectangle VirtualScreen { get; set; } = new(0, 0, 1920, 1080);

    public List<Point> CursorPositionsSet { get; } = [];

    public bool Send(ReadOnlySpan<InputEvent> inputs)
    {
        Batches.Add(inputs.ToArray());
        return !Reject;
    }

    public void SetCursorPosition(Point position) => CursorPositionsSet.Add(position);

    public int KeepDisplayAwakeCalls { get; private set; }

    public void KeepDisplayAwake() => KeepDisplayAwakeCalls++;
}
