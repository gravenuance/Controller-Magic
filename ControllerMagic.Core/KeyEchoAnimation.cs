namespace ControllerMagic;

internal readonly record struct EchoFrame(double Opacity, double Scale);

// Timing of the typed-letter echo: it stays readable at first, then fades and shrinks to half size.
internal sealed class KeyEchoAnimation(TimeProvider clock)
{
    internal static readonly TimeSpan Duration = TimeSpan.FromSeconds(0.7);
    internal const double EndScale = 0.5;

    private long? _startedAt;

    public void Start() => _startedAt = clock.GetTimestamp();

    public void Stop() => _startedAt = null;

    // Null once the echo has faded out, or before any letter was typed.
    public EchoFrame? Current()
    {
        if (_startedAt is not { } started)
            return null;

        double t = clock.GetElapsedTime(started) / Duration;
        if (t >= 1)
        {
            _startedAt = null;
            return null;
        }

        double easeOut = 1 - (1 - t) * (1 - t);
        return new EchoFrame(Opacity: 1 - t * t, Scale: 1 - (1 - EndScale) * easeOut);
    }
}
