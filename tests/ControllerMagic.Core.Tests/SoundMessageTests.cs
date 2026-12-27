using Xunit;

namespace ControllerMagic.Tests;

public class SoundMessageTests
{
    [Theory]
    [InlineData(0, false, SpeakerIcon.NoWaves, "Volume 0%")]
    [InlineData(1, false, SpeakerIcon.OneWave, "Volume 1%")]
    [InlineData(33, false, SpeakerIcon.OneWave, "Volume 33%")]
    [InlineData(34, false, SpeakerIcon.TwoWaves, "Volume 34%")]
    [InlineData(66, false, SpeakerIcon.TwoWaves, "Volume 66%")]
    [InlineData(67, false, SpeakerIcon.ThreeWaves, "Volume 67%")]
    [InlineData(100, false, SpeakerIcon.ThreeWaves, "Volume 100%")]
    [InlineData(40, true, SpeakerIcon.Muted, "Muted (40%)")]
    public void ForVolume_ShowsTheLevelAndAMatchingSpeaker_InOneWidth(int percent, bool muted, object icon, string text)
    {
        Assert.Equal(new SoundMessage(text, (SpeakerIcon)icon, "Muted (100%)"), SoundMessage.ForVolume(new VolumeLevel(percent, muted)));
    }

    [Fact]
    public void Failures_SaySoWithAPlainSpeaker()
    {
        Assert.Equal(new SoundMessage("Couldn't change the volume", SpeakerIcon.ThreeWaves), SoundMessage.ForVolume(null));
        Assert.Equal(new SoundMessage("Couldn't switch sound output", SpeakerIcon.ThreeWaves), SoundMessage.ForOutput(null));
    }

    [Fact]
    public void ForOutput_IsItsName()
    {
        Assert.Equal(new SoundMessage("TV é", SpeakerIcon.ThreeWaves), SoundMessage.ForOutput(new SoundOutput("tv", "TV é")));
    }
}
