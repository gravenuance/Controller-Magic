namespace ControllerMagic;

internal sealed class LinuxSoundOutputs(SoundServer server) : ISoundOutputs
{
    public IReadOnlyList<SoundOutput> Active() =>
        [.. server.Sinks().Where(sink => sink.IsConnected).Select(sink => new SoundOutput(sink.Name, sink.Description))];

    public string? DefaultId() => server.DefaultSinkName();

    // Programs that are playing move along, as when the user picks an output in the desktop's settings.
    public void SetDefault(string id) => server.SetDefaultSink(id);
}

internal sealed class LinuxVolume(SoundServer server) : ISystemVolume
{
    // As far as one press of a volume key goes in GNOME.
    private const int StepSize = SoundServer.FullVolume * 6 / 100;

    // The output as it was before it went silent: at 0 its channels no longer show the balance.
    private Sink? _lastAudible;

    public IVolumeEndpoint Open()
    {
        string name = server.DefaultSinkName();
        var sink = server.Sinks().FirstOrDefault(sink => sink.Name == name)
            ?? throw new InvalidOperationException("no default sound output");
        if (sink.Volumes.Any(volume => volume > 0))
            _lastAudible = sink;
        return new Endpoint(server, sink, _lastAudible?.Name == name ? _lastAudible.Volumes : sink.Volumes);
    }

    private sealed class Endpoint(SoundServer server, Sink sink, IReadOnlyList<int> balance) : IVolumeEndpoint
    {
        private IReadOnlyList<int> _volumes = sink.Volumes;
        private bool _muted = sink.IsMuted;

        private int Loudest => _volumes.Max();

        public void Step(VolumeStep step)
        {
            int before = Loudest;
            int after = step switch
            {
                // The desktop's settings can go over 100%; a step up leaves that alone.
                VolumeStep.Up => Math.Max(before, Math.Min(before + StepSize, SoundServer.FullVolume)),
                VolumeStep.Down => Math.Max(before - StepSize, 0),
                _ => throw new ArgumentOutOfRangeException(nameof(step), step, null),
            };

            // In proportion, so the balance between left and right stays.
            int loudest = balance.Max();
            int[] volumes = [.. balance.Select(volume => loudest == 0 ? after : (int)((long)volume * after / loudest))];
            server.SetVolumes(sink.Name, volumes);
            _volumes = volumes;
        }

        public bool IsMuted() => _muted;

        public void SetMuted(bool muted)
        {
            server.SetMuted(sink.Name, muted);
            _muted = muted;
        }

        public float Level() => (float)Loudest / SoundServer.FullVolume;

        public void Dispose()
        {
        }
    }
}
