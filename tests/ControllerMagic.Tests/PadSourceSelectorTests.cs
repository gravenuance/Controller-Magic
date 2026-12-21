using ControllerMagic;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

public class PadSourceSelectorTests
{
    private static readonly PadState Idle = new() { IsConnected = true };
    private static readonly PadState Pressing = new() { IsConnected = true, Buttons = PadButtons.A };
    private static readonly PadState Drifting = new() { IsConnected = true, LeftThumbX = 30000, RightTrigger = 255 };

    private readonly FakeTimeProvider _clock = new();
    private readonly PadSourceSelector _selector;

    public PadSourceSelectorTests()
    {
        _selector = new PadSourceSelector(_clock);
    }

    private PadSource Tick(PadState? xinput, PadState? sdl)
    {
        var source = _selector.Choose(xinput, sdl);
        _clock.Advance(TimeSpan.FromMilliseconds(8));
        return source;
    }

    [Fact]
    public void IdleXInputPad_NeverTakesOverFromTheSdlPadInUse()
    {
        Tick(Idle, Pressing);

        for (int tick = 0; tick < 100; tick++)
            Assert.Equal(PadSource.Sdl, Tick(Idle, tick % 2 == 0 ? Pressing : Idle));
    }

    [Fact]
    public void BothPresentAndIdle_SdlWinsTheTie()
    {
        Assert.Equal(PadSource.Sdl, Tick(Idle, Idle));
    }

    [Fact]
    public void BothPresent_TheOnePressingAtStartWins()
    {
        Assert.Equal(PadSource.XInput, Tick(Pressing, Idle));
    }

    [Fact]
    public void AButtonPressOnTheOtherPad_TakesOverAndKeepsIt()
    {
        Tick(Idle, Idle);
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(PadSource.XInput, Tick(Pressing, Idle));
        Assert.Equal(PadSource.XInput, Tick(Idle, Idle));
        Assert.Equal(PadSource.XInput, Tick(Pressing, Idle));
    }

    [Fact]
    public void ADriftingStickOrTriggerOnTheCurrentPad_DoesNotBlockATakeover()
    {
        Tick(Idle, Drifting);
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(PadSource.XInput, Tick(Pressing, Drifting));
        for (int tick = 0; tick < 100; tick++)
            Assert.Equal(PadSource.XInput, Tick(Idle, Drifting));
    }

    [Fact]
    public void AButtonHeldOnTheCurrentPad_BlocksATakeover()
    {
        Tick(Idle, Idle);
        Tick(Idle, Pressing);
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(PadSource.Sdl, Tick(Pressing, Pressing));
    }

    // DS4Windows or Steam Input can mirror one pad onto both readers, a tick or two apart.
    [Fact]
    public void APadMirroredOntoBothReaders_DoesNotFlipOnEveryPress()
    {
        Tick(Idle, Idle);
        for (int press = 0; press < 5; press++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(PadSource.Sdl, Tick(Idle, Pressing));
            Assert.Equal(PadSource.Sdl, Tick(Pressing, Pressing));
            Assert.Equal(PadSource.Sdl, Tick(Pressing, Idle));
            Assert.Equal(PadSource.Sdl, Tick(Idle, Idle));
        }
    }

    [Fact]
    public void AMirrorThatReachesTheOtherReaderFirst_MovesControlOnceThenStays()
    {
        Tick(Idle, Idle);
        for (int press = 0; press < 5; press++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(PadSource.XInput, Tick(Pressing, Idle));
            Assert.Equal(PadSource.XInput, Tick(Pressing, Pressing));
            Assert.Equal(PadSource.XInput, Tick(Idle, Pressing));
            Assert.Equal(PadSource.XInput, Tick(Idle, Idle));
        }
    }

    [Fact]
    public void OnlyOnePadPresent_IsChosenPressingOrNot()
    {
        Assert.Equal(PadSource.XInput, Tick(Idle, null));
        Assert.Equal(PadSource.Sdl, Tick(null, Idle));
        Assert.Equal(PadSource.None, Tick(null, null));
    }

    [Fact]
    public void ThePadInUseLeaves_TheOtherTakesOverAtOnce()
    {
        Tick(Idle, Pressing);

        Assert.Equal(PadSource.XInput, Tick(Idle, null));
    }
}
