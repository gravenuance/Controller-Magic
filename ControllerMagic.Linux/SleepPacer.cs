namespace ControllerMagic;

// Linux sleeps to well within a millisecond by itself, so this needs no timer of its own.
internal sealed class SleepPacer : IPollPacer
{
    public void Wait(int milliseconds) => Thread.Sleep(milliseconds);

    public void Dispose()
    {
    }
}
