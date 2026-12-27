using Xunit;

namespace ControllerMagic.Tests;

public class WheelLookTests
{
    [Fact]
    public void EveryKeysTile_IsInsideTheWindow()
    {
        const float middle = WheelLook.WindowSize / 2f;
        var window = new Rectangle(0, 0, WheelLook.WindowSize, WheelLook.WindowSize);
        var layout = Daisywheel.Layout;

        var cutOff = new List<char>();
        for (int layer = 0; layer < layout.GetLength(0); layer++)
        for (int sector = 0; sector < layout.GetLength(1); sector++)
        for (int slot = 0; slot < layout.GetLength(2); slot++)
        {
            var entry = layout[layer, sector, slot];
            if (entry.Key != VirtualKey.None && !window.Contains(WheelTiles.PaintArea(sector, slot, middle, middle)))
                cutOff.Add(entry.Display);
        }

        Assert.Empty(cutOff);
    }

    [Fact]
    public void Label_IsTheTilesCharacter_AndNothingForAnEmptySlot()
    {
        Assert.Equal("q", WheelLook.Label(0, 0, 3));
        Assert.Equal("1", WheelLook.Label(1, 0, 0));
        Assert.Equal("\\", WheelLook.Label(2, 7, 1));
        Assert.Null(WheelLook.Label(0, 2, 3));
    }

    [Theory]
    [InlineData(0, 20, 22, 27)]
    [InlineData(0.5, 104, 78, 39)]
    [InlineData(1, 200, 141, 53)]
    public void TileColour_GoesFromSurfaceToAccent_DarkenedByWhatTheyLetThrough(float level, int red, int green, int blue)
    {
        Assert.Equal(Color.FromArgb(red, green, blue), WheelLook.TileColour(level));
    }
}
