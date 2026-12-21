using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class PadSourceSelectorTests
{
    private readonly PadSourceSelector _selector = new();

    [Fact]
    public void IdleXInputPad_NeverTakesOverFromAnActiveSdlPad()
    {
        Assert.Equal(PadSource.Sdl, _selector.Choose(xinputConnected: true, xinputActive: false, sdlConnected: true, sdlActive: true));

        for (int tick = 0; tick < 10; tick++)
            Assert.Equal(PadSource.Sdl, _selector.Choose(xinputConnected: true, xinputActive: false, sdlConnected: true, sdlActive: tick % 2 == 0));
    }

    [Fact]
    public void BothPresentAndIdle_SdlWinsTheTie()
    {
        Assert.Equal(PadSource.Sdl, _selector.Choose(true, false, true, false));
    }

    [Fact]
    public void TheOtherPadShowingInputWhileTheCurrentIsIdle_TakesOver()
    {
        _selector.Choose(true, false, true, false);

        Assert.Equal(PadSource.XInput, _selector.Choose(xinputConnected: true, xinputActive: true, sdlConnected: true, sdlActive: false));
        Assert.Equal(PadSource.XInput, _selector.Choose(true, false, true, false));
        Assert.Equal(PadSource.Sdl, _selector.Choose(true, false, true, true));
    }

    [Fact]
    public void BothActive_TheCurrentPadKeepsTheInput()
    {
        _selector.Choose(true, true, false, false);

        Assert.Equal(PadSource.XInput, _selector.Choose(true, true, true, true));
    }

    [Fact]
    public void OnlyOnePadPresent_IsChosenActiveOrNot()
    {
        Assert.Equal(PadSource.XInput, _selector.Choose(true, false, false, false));
        Assert.Equal(PadSource.Sdl, _selector.Choose(false, false, true, false));
        Assert.Equal(PadSource.None, _selector.Choose(false, false, false, false));
    }

    [Fact]
    public void ThePadInUseLeaves_TheOtherTakesOverAtOnce()
    {
        _selector.Choose(true, false, true, true);

        Assert.Equal(PadSource.XInput, _selector.Choose(true, false, false, false));
    }
}
