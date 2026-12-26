using Xunit;

namespace ControllerMagic.Tests;

// The whole loop on its own thread: the real SDL with a virtual pad in, the fakes' record out.
[Collection(VirtualPad.SdlCollection)]
public sealed class PollLoopTests
{
    // Far more ticks than any script here needs, so a loop that never gets there fails instead of hanging.
    private const int MaxTicks = 2000;

    // Paces the loop with a script instead of the clock: it runs between ticks, on the poll thread,
    // is given each wait the loop asks for, and returns true once it has seen what it wants.
    private sealed class ScriptedPacer(Func<int, bool> script) : IPollPacer
    {
        private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _ticks;

        public Task Finished => _finished.Task;

        public bool Disposed { get; private set; }

        public void Wait(int milliseconds)
        {
            if (_finished.Task.IsCompleted)
                return;

            try
            {
                if (script(milliseconds))
                    _finished.SetResult();
                else if (++_ticks == MaxTicks)
                    _finished.SetException(new TimeoutException($"The script wasn't done after {MaxTicks} ticks."));
            }
            catch (InvalidOperationException ex)
            {
                _finished.SetException(ex);
            }
        }

        public void Dispose() => Disposed = true;
    }

    private static async Task Run(FakeDesktopInput input, FakeForegroundWindow foreground, Func<int, bool> script)
    {
        VirtualPad.IgnoreRealPads();
        using var pacer = new ScriptedPacer(script);
        using var poller = TestPoller.Create(input: input, foreground: foreground, createPacer: () => pacer);

        poller.Start();
        try
        {
            await pacer.Finished.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
        finally
        {
            Assert.True(poller.Stop(Timeout.InfiniteTimeSpan));
        }

        Assert.True(pacer.Disposed);
    }

    [Fact]
    public async Task PadPressedThenUnplugged_HoldsAndReleasesTheMouseButton()
    {
        var input = new FakeDesktopInput();
        VirtualPad? pad = null;

        await Run(input, new FakeForegroundWindow(), _ =>
        {
            // The loop opens a new pad on its next tick, and only an open one can be pressed.
            if (pad is null)
                pad = new VirtualPad();
            else if (input.Batches.Count == 0)
                pad.PressSouth();
            else if (input.Batches.Count == 1)
                pad.Unplug();

            return input.Batches.Count == 2;
        });
        pad?.Dispose();

        Assert.Equal([new InputEvent(InputAction.LeftDown)], input.Batches[0]);
        Assert.Equal([new InputEvent(InputAction.LeftUp)], input.Batches[1]);
    }

    [Fact]
    public async Task PadArrivesDuringAFullscreenGame_IsLeftToTheGame()
    {
        var input = new FakeDesktopInput();
        var foreground = new FakeForegroundWindow { State = ForegroundState.Fullscreen, Process = "eldenring" };
        var waits = new List<int>();
        VirtualPad? pad = null;

        await Run(input, foreground, wait =>
        {
            waits.Add(wait);
            if (pad is null)
                pad = new VirtualPad();
            else
                pad.PressSouth();

            return waits.Count == 6;
        });
        pad?.Dispose();

        Assert.Equal([250, 100, 100, 100, 100, 100], waits);
        Assert.Empty(input.Batches);
    }
}
