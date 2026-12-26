namespace ControllerMagic.Tests;

// Steps by 2%, Windows' default.
internal sealed class FakeVolume : ISystemVolume
{
    public float Scalar { get; set; } = 0.5f;
    public bool Muted { get; set; }
    public Exception? Fail { get; set; }
    public int OpenEndpoints { get; set; }

    public IVolumeEndpoint Open()
    {
        OpenEndpoints++;
        return new FakeEndpoint(this);
    }
}

internal sealed class FakeEndpoint(FakeVolume volume) : IVolumeEndpoint
{
    public void Step(VolumeStep step)
    {
        if (volume.Fail is not null)
            throw volume.Fail;
        volume.Scalar = Math.Clamp(volume.Scalar + (step == VolumeStep.Up ? 0.02f : -0.02f), 0f, 1f);
    }

    public bool IsMuted() => volume.Muted;

    public void SetMuted(bool muted) => volume.Muted = muted;

    public float Level() => volume.Scalar;

    public void Dispose() => volume.OpenEndpoints--;
}
