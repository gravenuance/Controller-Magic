namespace ControllerMagic;

internal enum VolumeStep
{
    Up,
    Down,
}

// Percent is what the desktop's own volume display shows: 0..100, or more on Linux.
internal readonly record struct VolumeLevel(int Percent, bool Muted);

internal interface ISystemVolume
{
    // The default playback device as it is now; one step works on one device throughout.
    IVolumeEndpoint Open();
}

internal interface IVolumeEndpoint : IDisposable
{
    void Step(VolumeStep step);

    bool IsMuted();

    void SetMuted(bool muted);

    // 1 is 100%.
    float Level();
}

// Steps the system volume the way the keyboard volume keys do, including unmuting on a step up,
// and reports the result so it can be shown.
internal sealed class VolumeStepper(ISystemVolume volume)
{
    // Held-down repeats run as separate tasks; each must step from where the last one left off,
    // and report in that same order, or the cue could end on an older level.
    private readonly Lock _gate = new();

    // report gets the new level, or null when there's no playback device or the system refused the change.
    public void Step(VolumeStep step, Action<VolumeLevel?> report)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (_gate)
            report(TryStep(step));
    }

    // For a held button: skipped while another step is still running, so a slow sound system can't build
    // up a queue that keeps changing the volume after the button is let go.
    public void Repeat(VolumeStep step, Action<VolumeLevel?> report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (!_gate.TryEnter())
            return;

        try
        {
            report(TryStep(step));
        }
        finally
        {
            _gate.Exit();
        }
    }

    private VolumeLevel? TryStep(VolumeStep step)
    {
        try
        {
            using var endpoint = volume.Open();
            if (step == VolumeStep.Up && endpoint.IsMuted())
                endpoint.SetMuted(false);

            endpoint.Step(step);
            return new VolumeLevel((int)MathF.Round(endpoint.Level() * 100f), endpoint.IsMuted());
        }
        catch (Exception ex) when (SoundFailure.IsExpected(ex))
        {
            AppLog.Default.Warning($"VolumeStepper: couldn't change the volume (HRESULT 0x{ex.HResult:X8})", ex);
            return null;
        }
    }
}
