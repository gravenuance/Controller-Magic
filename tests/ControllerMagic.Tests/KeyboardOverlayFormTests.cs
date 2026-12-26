using Xunit;

namespace ControllerMagic.Tests;

public class KeyboardOverlayFormTests
{
    [Fact]
    public void TileLabels_MatchTheLayoutsDisplayCharacters()
    {
        var layout = Daisywheel.Layout;

        for (int layer = 0; layer < layout.GetLength(0); layer++)
        for (int sector = 0; sector < layout.GetLength(1); sector++)
        for (int index = 0; index < layout.GetLength(2); index++)
            Assert.Equal(layout[layer, sector, index].Display.ToString(), KeyboardOverlayForm.TileLabels[layer, sector, index]);
    }
}
