using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class SoundToastTests
{
    [Theory]
    [InlineData(0, false, SoundToast.Volume0Glyph, "Volume 0%")]
    [InlineData(1, false, SoundToast.Volume1Glyph, "Volume 1%")]
    [InlineData(33, false, SoundToast.Volume1Glyph, "Volume 33%")]
    [InlineData(34, false, SoundToast.Volume2Glyph, "Volume 34%")]
    [InlineData(66, false, SoundToast.Volume2Glyph, "Volume 66%")]
    [InlineData(67, false, SoundToast.Volume3Glyph, "Volume 67%")]
    [InlineData(100, false, SoundToast.Volume3Glyph, "Volume 100%")]
    [InlineData(40, true, SoundToast.MutedGlyph, "Muted (40%)")]
    public void VolumeCue_ShowsTheLevelAndAMatchingSpeaker(int percent, bool muted, string glyph, string text)
    {
        var level = new VolumeLevel(percent, muted);

        Assert.Equal(glyph, SoundToast.VolumeGlyph(level));
        Assert.Equal(text, SoundToast.VolumeText(level));
    }

    [Fact]
    public void VolumeCue_Failure_SaysSoWithAPlainSpeaker()
    {
        Assert.Equal(SoundToast.SpeakerGlyph, SoundToast.VolumeGlyph(null));
        Assert.Equal("Couldn't change the volume", SoundToast.VolumeText(null));
    }
}
