using Xunit;

namespace ControllerMagic.Tests;

public class SoundToastTests
{
    [Fact]
    public void Glyph_IsDifferentForEverySpeaker()
    {
        var glyphs = Enum.GetValues<SpeakerIcon>().Select(SoundToast.Glyph).ToList();

        Assert.Equal(
            [SoundToast.MutedGlyph, SoundToast.Volume0Glyph, SoundToast.Volume1Glyph, SoundToast.Volume2Glyph, SoundToast.Volume3Glyph],
            glyphs);
    }
}
