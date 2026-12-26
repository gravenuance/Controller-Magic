using ControllerMagic;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

public class ActivePadSelectorTests
{
    // An Xbox pad is read through XInput, so it has no device path of its own.
    private const uint Xbox = 1;
    private const uint DualSense = 2;
    private const uint SecondXbox = 3;

    private readonly FakeTimeProvider _clock = new();
    private readonly ActivePadSelector _selector;

    public ActivePadSelectorTests()
    {
        _selector = new ActivePadSelector(_clock);
    }

    private static PadReading Idle(uint id) => new(id, PadButtons.None, HasOwnPath: id == DualSense);

    private static PadReading Pressing(uint id) => new(id, PadButtons.A, HasOwnPath: id == DualSense);

    private uint? Tick(params PadReading[] pads)
    {
        var chosen = _selector.Choose(pads);
        _clock.Advance(TimeSpan.FromMilliseconds(8));
        return chosen;
    }

    [Fact]
    public void AnIdlePadListedFirst_NeverTakesOverFromThePadInUse()
    {
        Tick(Idle(Xbox), Pressing(DualSense));

        for (int tick = 0; tick < 100; tick++)
            Assert.Equal(DualSense, Tick(Idle(Xbox), tick % 2 == 0 ? Pressing(DualSense) : Idle(DualSense)));
    }

    [Fact]
    public void AllIdleAtStart_ThePadWithItsOwnPathWinsTheTie()
    {
        Assert.Equal(DualSense, Tick(Idle(Xbox), Idle(DualSense)));
    }

    [Fact]
    public void AtStart_ThePadBeingPressedWins()
    {
        Assert.Equal(Xbox, Tick(Pressing(Xbox), Idle(DualSense)));
    }

    [Fact]
    public void AButtonPressOnAnotherPad_TakesOverAndKeepsIt()
    {
        Tick(Idle(Xbox), Idle(DualSense));
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(Xbox, Tick(Pressing(Xbox), Idle(DualSense)));
        Assert.Equal(Xbox, Tick(Idle(Xbox), Idle(DualSense)));
        Assert.Equal(Xbox, Tick(Pressing(Xbox), Idle(DualSense)));
    }

    [Fact]
    public void AButtonPressOnASecondXboxPad_TakesOverFromTheFirst()
    {
        Assert.Equal(Xbox, Tick(Idle(Xbox), Idle(SecondXbox)));
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(SecondXbox, Tick(Idle(Xbox), Pressing(SecondXbox)));
        Assert.Equal(SecondXbox, Tick(Idle(Xbox), Idle(SecondXbox)));
    }

    [Fact]
    public void AButtonHeldOnTheCurrentPad_BlocksATakeover()
    {
        Tick(Idle(Xbox), Idle(DualSense));
        Tick(Idle(Xbox), Pressing(DualSense));
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(DualSense, Tick(Pressing(Xbox), Pressing(DualSense)));
    }

    [Fact]
    public void AButtonAlreadyHeldWhenTheCurrentPadIsReleased_IsNotANewPress()
    {
        Tick(Idle(Xbox), Pressing(DualSense));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Tick(Pressing(Xbox), Pressing(DualSense));
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(DualSense, Tick(Pressing(Xbox), Idle(DualSense)));
    }

    // DS4Windows or Steam Input can mirror one pad as a second one, a tick or two apart.
    [Fact]
    public void AMirroredPad_DoesNotFlipOnEveryPress()
    {
        Tick(Idle(Xbox), Idle(DualSense));
        for (int press = 0; press < 5; press++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(DualSense, Tick(Idle(Xbox), Pressing(DualSense)));
            Assert.Equal(DualSense, Tick(Pressing(Xbox), Pressing(DualSense)));
            Assert.Equal(DualSense, Tick(Pressing(Xbox), Idle(DualSense)));
            Assert.Equal(DualSense, Tick(Idle(Xbox), Idle(DualSense)));
        }
    }

    [Fact]
    public void AMirrorThatIsReadFirst_MovesControlOnceThenStays()
    {
        Tick(Idle(Xbox), Idle(DualSense));
        for (int press = 0; press < 5; press++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(Xbox, Tick(Pressing(Xbox), Idle(DualSense)));
            Assert.Equal(Xbox, Tick(Pressing(Xbox), Pressing(DualSense)));
            Assert.Equal(Xbox, Tick(Idle(Xbox), Pressing(DualSense)));
            Assert.Equal(Xbox, Tick(Idle(Xbox), Idle(DualSense)));
        }
    }

    [Fact]
    public void OnlyOnePadPresent_IsChosenPressingOrNot()
    {
        Assert.Equal(Xbox, Tick(Idle(Xbox)));
        Assert.Equal(DualSense, Tick(Idle(DualSense)));
        Assert.Null(Tick());
    }

    [Fact]
    public void ThePadInUseLeaves_AnotherTakesOverAtOnce()
    {
        Tick(Idle(Xbox), Pressing(DualSense));

        Assert.Equal(Xbox, Tick(Idle(Xbox)));
    }

    // Regression: the untouched wired pad kept control, so a pad switched back on did nothing until a button press.
    [Fact]
    public void APadThatComesBackIdle_TakesOverFromAnUntouchedOneAndKeepsIt()
    {
        Tick(Idle(Xbox), Pressing(DualSense));
        Tick(Idle(Xbox));

        Assert.Equal(DualSense, Tick(Idle(Xbox), Idle(DualSense)));
        Assert.Equal(DualSense, Tick(Idle(Xbox), Idle(DualSense)));
    }

    [Fact]
    public void ASecondPadOfTheSameKindArrives_TakesOverFromAnUntouchedOne()
    {
        Tick(Idle(Xbox));

        Assert.Equal(SecondXbox, Tick(Idle(Xbox), Idle(SecondXbox)));
    }

    [Fact]
    public void APadArrivesIdle_DoesNotTakeOverFromOneThatWasPressed()
    {
        Tick(Idle(Xbox));
        Tick(Pressing(Xbox));
        Tick(Idle(Xbox));
        _clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(Xbox, Tick(Idle(Xbox), Idle(DualSense)));
    }

    [Fact]
    public void APadArrivesIdle_DoesNotTakeOverFromOneThatGotControlByAPress()
    {
        Tick(Idle(Xbox), Idle(SecondXbox));
        Tick(Idle(Xbox), Pressing(SecondXbox));
        _clock.Advance(TimeSpan.FromMinutes(1));
        Tick(Idle(Xbox), Idle(SecondXbox));

        Assert.Equal(SecondXbox, Tick(Idle(Xbox), Idle(SecondXbox), Idle(DualSense)));
    }

    [Fact]
    public void APadArrivesIdleWhileAnotherIsPressed_ThePressWins()
    {
        Tick(Idle(Xbox), Idle(SecondXbox));

        Assert.Equal(SecondXbox, Tick(Idle(Xbox), Pressing(SecondXbox), Idle(DualSense)));
    }

    // A press from an earlier turn doesn't count once control only falls back to that pad.
    [Fact]
    public void APadComesBack_TakesOverFromAFallbackPadPressedLongAgo()
    {
        Tick(Pressing(Xbox), Idle(DualSense));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Tick(Idle(Xbox), Pressing(DualSense));
        Tick(Idle(Xbox));

        Assert.Equal(DualSense, Tick(Idle(Xbox), Idle(DualSense)));
    }

    // A pad driven only by its sticks was never pressed, and a mirror of it must not take over.
    [Fact]
    public void APadWithoutItsOwnPathArrives_DoesNotTakeOverFromOneThatHasIt()
    {
        Tick(Idle(DualSense));

        Assert.Equal(DualSense, Tick(Idle(Xbox), Idle(DualSense)));
    }
}
