using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class VolumeStepperTests
{
    private static List<VolumeLevel?> StepAndCollect(FakeVolume volume, VolumeStep step)
    {
        var reported = new List<VolumeLevel?>();
        new VolumeStepper(volume).Step(step, reported.Add);
        return reported;
    }

    [Theory]
    [InlineData(VolumeStep.Up, 52)]
    [InlineData(VolumeStep.Down, 48)]
    internal void Step_ReportsTheNewLevelOnceAndReleasesTheEndpoint(VolumeStep step, int expectedPercent)
    {
        var volume = new FakeVolume();

        var reported = StepAndCollect(volume, step);

        Assert.Equal([new VolumeLevel(expectedPercent, Muted: false)], reported);
        Assert.Equal(0, volume.OpenEndpoints);
    }

    // As the keyboard volume-up key does.
    [Fact]
    public void Step_UpWhileMuted_Unmutes()
    {
        var volume = new FakeVolume { Muted = true };

        var reported = StepAndCollect(volume, VolumeStep.Up);

        Assert.False(volume.Muted);
        Assert.Equal([new VolumeLevel(52, Muted: false)], reported);
    }

    [Fact]
    public void Step_DownWhileMuted_StaysMuted()
    {
        var reported = StepAndCollect(new FakeVolume { Muted = true }, VolumeStep.Down);

        Assert.Equal([new VolumeLevel(48, Muted: true)], reported);
    }

    [Fact]
    public void Step_WindowsRefuses_ReportsNullAndReleasesTheEndpoint()
    {
        var volume = new FakeVolume { Fail = new UnauthorizedAccessException("refused") };

        var reported = StepAndCollect(volume, VolumeStep.Up);

        Assert.Equal([null], reported);
        Assert.Equal(0, volume.OpenEndpoints);
    }

    [Fact]
    public void Step_NoPlaybackDevice_ReportsNull()
    {
        var volume = new FakeVolume { Fail = new InvalidOperationException("no default playback device") };

        Assert.Equal([null], StepAndCollect(volume, VolumeStep.Down));
    }

    [Fact]
    public async Task Repeat_WhileAStepIsRunning_IsSkipped()
    {
        var volume = new FakeVolume();
        var stepper = new VolumeStepper(volume);
        var running = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var reported = new List<VolumeLevel?>();
        var ct = TestContext.Current.CancellationToken;

        var first = Task.Run(() => stepper.Step(VolumeStep.Up, _ =>
        {
            running.SetResult();
            release.Task.Wait(ct);
        }), ct);
        await running.Task.WaitAsync(ct);
        var repeat = Task.Run(() => stepper.Repeat(VolumeStep.Up, reported.Add), ct);
        await Task.WhenAny(repeat, Task.Delay(1000, ct));
        bool returnedAtOnce = repeat.IsCompleted;
        release.SetResult();
        await Task.WhenAll(first, repeat).WaitAsync(ct);

        Assert.True(returnedAtOnce);
        Assert.Empty(reported);
        Assert.Equal(0.52f, volume.Scalar, 0.001f);
    }

    [Fact]
    public void Repeat_NothingRunning_Steps()
    {
        var reported = new List<VolumeLevel?>();

        new VolumeStepper(new FakeVolume()).Repeat(VolumeStep.Up, reported.Add);

        Assert.Equal([new VolumeLevel(52, Muted: false)], reported);
    }

    // Regression: the level was reported after the lock, so overlapping repeats could show an older level last.
    [Fact]
    public async Task Step_ANewStepWaitsUntilThePreviousOneHasReported()
    {
        var stepper = new VolumeStepper(new FakeVolume());
        var order = new List<int>();
        var firstReporting = new TaskCompletionSource();
        var releaseFirst = new TaskCompletionSource();
        var ct = TestContext.Current.CancellationToken;

        var first = Task.Run(() => stepper.Step(VolumeStep.Up, level =>
        {
            firstReporting.SetResult();
            releaseFirst.Task.Wait(ct);
            lock (order) order.Add(level!.Value.Percent);
        }), ct);
        await firstReporting.Task.WaitAsync(ct);
        var second = Task.Run(() => stepper.Step(VolumeStep.Up, level => { lock (order) order.Add(level!.Value.Percent); }), ct);
        await Task.Delay(100, ct);
        bool secondFinishedEarly = second.IsCompleted;
        releaseFirst.SetResult();
        await Task.WhenAll(first, second).WaitAsync(ct);

        Assert.False(secondFinishedEarly);
        Assert.Equal([52, 54], order);
    }
}
