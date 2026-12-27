namespace ControllerMagic;

// The speaker next to a message, by how many waves it has.
internal enum SpeakerIcon
{
    Muted,
    NoWaves,
    OneWave,
    TwoWaves,
    ThreeWaves,
}

// What to show for a moment after the volume or the sound output was changed.
// WidestText: wider text whose width the message keeps, so repeated updates don't resize it.
internal readonly record struct SoundMessage(string Text, SpeakerIcon Icon, string? WidestText = null)
{
    // A held volume step updates the message ten times a second; sized for the widest level, it
    // stays put instead of jumping as the digits and speaker waves change.
    private const string WidestVolumeText = "Muted (100%)";

    // The speaker shows as many waves as the volume fills thirds, as in Windows' own flyout.
    public static SoundMessage ForVolume(VolumeLevel? level) => level switch
    {
        null => new("Couldn't change the volume", SpeakerIcon.ThreeWaves),
        { Muted: true, Percent: var percent } => new($"Muted ({percent}%)", SpeakerIcon.Muted, WidestVolumeText),
        { Percent: var percent } => new($"Volume {percent}%", percent switch
        {
            0 => SpeakerIcon.NoWaves,
            <= 33 => SpeakerIcon.OneWave,
            <= 66 => SpeakerIcon.TwoWaves,
            _ => SpeakerIcon.ThreeWaves,
        }, WidestVolumeText),
    };

    public static SoundMessage ForOutput(SoundOutput? output) =>
        new(output?.Name ?? "Couldn't switch sound output", SpeakerIcon.ThreeWaves);
}
