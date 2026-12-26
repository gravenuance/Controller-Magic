namespace ControllerMagic.Tests;

// Records each batch and cursor step; Reject makes the system drop the next ones, as Windows does for an elevated window.
internal sealed class FakeDesktopInput : IDesktopInput
{
    public List<InputEvent[]> Batches { get; } = [];

    public bool Reject { get; set; }

    public List<Point> CursorSteps { get; } = [];

    public bool Send(ReadOnlySpan<InputEvent> inputs)
    {
        Batches.Add(inputs.ToArray());
        return !Reject;
    }

    public void MoveCursor(int dx, int dy) => CursorSteps.Add(new Point(dx, dy));
}
