using System.Runtime.InteropServices;

namespace ControllerMagic;

internal enum VolumeStep
{
    Up,
    Down,
}

// Percent is 0..100, as Windows' own volume flyout shows it.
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

    // 0..1.
    float Level();
}

// Steps the system volume the way the keyboard volume keys do, including unmuting on a step up,
// and reports the result so it can be shown.
internal sealed class VolumeStepper(ISystemVolume volume)
{
    // Held-down repeats run as separate tasks; each must step from where the last one left off,
    // and report in that same order, or the cue could end on an older level.
    private readonly Lock _gate = new();

    // report gets the new level, or null when there's no playback device or Windows refused the change.
    public void Step(VolumeStep step, Action<VolumeLevel?> report)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (_gate)
            report(TryStep(step));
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
        // Interop turns a failing HRESULT into one of these, not always a COMException.
        catch (Exception ex) when (ex is ExternalException or UnauthorizedAccessException or InvalidCastException or ArgumentException or InvalidOperationException)
        {
            AppLog.Default.Warning($"VolumeStepper: couldn't change the volume (HRESULT 0x{ex.HResult:X8})", ex);
            return null;
        }
    }
}
