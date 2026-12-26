using System.Runtime.InteropServices;
using static ControllerMagic.CoreAudioInterop;

namespace ControllerMagic;

// IAudioEndpointVolume on the default playback device, which the volume keys also change. Its
// step size is Windows' own, so a step here matches a key press.
internal sealed class CoreAudioVolume : ISystemVolume
{
    private static readonly Guid AudioEndpointVolumeId = typeof(IAudioEndpointVolume).GUID;

    public IVolumeEndpoint Open()
    {
        var device = DefaultRenderDevice() ?? throw new InvalidOperationException("no default playback device");
        try
        {
            return new Endpoint((IAudioEndpointVolume)device.Activate(AudioEndpointVolumeId, CLSCTX_ALL, 0));
        }
        finally
        {
            _ = Marshal.ReleaseComObject(device);
        }
    }

    // Released when done rather than left to the finalizer: a held step opens ten a second.
    private sealed class Endpoint(IAudioEndpointVolume volume) : IVolumeEndpoint
    {
        public void Step(VolumeStep step)
        {
            switch (step)
            {
                case VolumeStep.Up:
                    volume.VolumeStepUp(Guid.Empty);
                    break;
                case VolumeStep.Down:
                    volume.VolumeStepDown(Guid.Empty);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(step), step, null);
            }
        }

        public bool IsMuted() => volume.GetMute();

        public void SetMuted(bool muted) => volume.SetMute(muted, Guid.Empty);

        public float Level() => volume.GetMasterVolumeLevelScalar();

        public void Dispose() => _ = Marshal.ReleaseComObject(volume);
    }
}
