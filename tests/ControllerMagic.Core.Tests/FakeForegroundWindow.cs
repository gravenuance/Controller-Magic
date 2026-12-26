namespace ControllerMagic.Tests;

internal sealed class FakeForegroundWindow : IForegroundWindow
{
    public ForegroundState State { get; set; }

    public string? Process { get; set; }

    public string WindowTitle { get; set; } = "";

    public int Reads { get; private set; }

    public ForegroundState Read(out nint window)
    {
        Reads++;
        window = State == ForegroundState.None ? 0 : 1;
        return State;
    }

    public string? ProcessName(nint window) => Process;

    public ReadOnlySpan<char> Title(nint window) => WindowTitle;

    public string ClassName(nint window) => "FakeWindow";
}
