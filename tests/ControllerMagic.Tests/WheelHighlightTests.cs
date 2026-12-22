using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

public class WheelHighlightTests
{
    private const float Centre = 250f;
    private static readonly OverlayFrame Up = new(KeyboardMode: true, Layer: 0, Sector: 0, Slot: 0);
    private static readonly OverlayFrame Left = Up with { Sector = 2 };
    private static readonly OverlayFrame Nothing = Up with { Sector = -1 };

    private readonly FakeTimeProvider _clock = new();
    private readonly WheelHighlight _highlight;

    public WheelHighlightTests()
    {
        _highlight = new WheelHighlight(_clock);
        _highlight.Reset(Up);
        AdvanceAfter(60, Up);
    }

    private IReadOnlyList<Rectangle>? AdvanceAfter(int milliseconds, OverlayFrame frame)
    {
        _clock.Advance(TimeSpan.FromMilliseconds(milliseconds));
        return _highlight.Advance(frame, Centre, Centre);
    }

    [Fact]
    public void Reset_StartsDark()
    {
        AdvanceAfter(30, Left);

        _highlight.Reset(Left);

        Assert.Equal(0, _highlight.Level(2, 0));
        Assert.Equal(0, _highlight.Level(0, 0));
    }

    [Fact]
    public void Advance_AfterTheWheelWasClosedForAWhile_StillFadesIn()
    {
        _clock.Advance(TimeSpan.FromSeconds(5));
        _highlight.Reset(Left);

        AdvanceAfter(30, Left);

        Assert.Equal(0.5f, _highlight.Level(2, 0), tolerance: 0.001f);
    }

    [Fact]
    public void Advance_SectorMoves_FadesTheNewTileInFasterThanTheOldOneOut()
    {
        AdvanceAfter(30, Left);

        Assert.Equal(0.5f, _highlight.Level(2, 0), tolerance: 0.001f);
        Assert.Equal(0.8333f, _highlight.Level(0, 0), tolerance: 0.001f);
    }

    [Theory]
    [InlineData(60, 1f, 0.6667f)]
    [InlineData(180, 1f, 0f)]
    [InlineData(5000, 1f, 0f)]
    public void Advance_LongAfterAMove_StopsAtFullyLitAndUnlit(int milliseconds, float newTile, float oldTile)
    {
        AdvanceAfter(milliseconds, Left);

        Assert.Equal(newTile, _highlight.Level(2, 0), tolerance: 0.001f);
        Assert.Equal(oldTile, _highlight.Level(0, 0), tolerance: 0.001f);
    }

    [Fact]
    public void Advance_BackToATileStillFading_ContinuesFromWhereItWas()
    {
        AdvanceAfter(90, Left);

        AdvanceAfter(6, Up);

        Assert.Equal(0.6f, _highlight.Level(0, 0), tolerance: 0.001f);
    }

    [Fact]
    public void Advance_SelectionUnchanged_RedrawsNothing() =>
        Assert.Empty(AdvanceAfter(16, Up)!);

    [Fact]
    public void Advance_FadeFinished_RedrawsNothingMore()
    {
        AdvanceAfter(180, Left);

        Assert.Empty(AdvanceAfter(16, Left)!);
    }

    // Sector 0 is straight up and sector 2 straight left, both in the innermost ring (140 px out).
    [Fact]
    public void Advance_SectorMoves_RedrawsOnlyTheOldAndNewTile()
    {
        var areas = AdvanceAfter(16, Left);

        Assert.NotNull(areas);
        Assert.Equal(2, areas.Count);
        Assert.Contains(areas, a => a.Contains(250, 110) && a.Width < 60 && a.Height < 60);
        Assert.Contains(areas, a => a.Contains(110, 250) && a.Width < 60 && a.Height < 60);
    }

    [Fact]
    public void Advance_StickLetGo_FadesOutTheTileItLeft()
    {
        var areas = AdvanceAfter(90, Nothing);

        Assert.NotNull(areas);
        Assert.True(Assert.Single(areas).Contains(250, 110));
        Assert.Equal(0.5f, _highlight.Level(0, 0), tolerance: 0.001f);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void Advance_ModeOrLayerChanged_RedrawsTheWholeWindow(bool keyboardMode, int layer) =>
        Assert.Null(AdvanceAfter(16, Up with { KeyboardMode = keyboardMode, Layer = layer }));

    [Fact]
    public void TileLabels_MatchTheLayoutsDisplayCharacters()
    {
        var layout = ControllerPoller.KeyboardLayout;

        for (int layer = 0; layer < layout.GetLength(0); layer++)
        for (int sector = 0; sector < layout.GetLength(1); sector++)
        for (int index = 0; index < layout.GetLength(2); index++)
            Assert.Equal(layout[layer, sector, index].Display.ToString(), KeyboardOverlayForm.TileLabels[layer, sector, index]);
    }
}
