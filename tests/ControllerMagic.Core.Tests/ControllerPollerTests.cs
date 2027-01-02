using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class ControllerPollerTests
{
    [Theory]
    [InlineData(true, true, false, CycleDirection.Next)]
    [InlineData(true, false, true, CycleDirection.Previous)]
    [InlineData(true, true, true, CycleDirection.Next)]
    [InlineData(false, true, false, null)]
    [InlineData(false, false, true, null)]
    [InlineData(true, false, false, null)]
    internal void SoundOutputCombo_OnlyRightTriggerWithUpOrDown_Cycles(bool rtDown, bool up, bool down, CycleDirection? expected)
    {
        Assert.Equal(expected, ControllerPoller.SoundOutputCombo(rtDown, up, down));
    }

    [Theory]
    [InlineData(true, true, false, VolumeStep.Up)]
    [InlineData(true, false, true, VolumeStep.Down)]
    [InlineData(true, true, true, VolumeStep.Up)]
    [InlineData(false, true, false, null)]
    [InlineData(false, false, true, null)]
    [InlineData(true, false, false, null)]
    internal void VolumeCombo_OnlyLeftTriggerWithUpOrDownHeld_StepsTheVolume(bool ltDown, bool up, bool down, VolumeStep? expected)
    {
        Assert.Equal(expected, ControllerPoller.VolumeCombo(ltDown, up, down));
    }

    [Theory]
    [InlineData(159, false, false)]
    [InlineData(160, false, true)]
    [InlineData(121, true, true)]
    [InlineData(120, true, false)]
    [InlineData(140, false, false)]
    [InlineData(140, true, true)]
    public void IsTriggerDown_PressesAt160AndReleasesAt120(int raw, bool wasDown, bool expected)
    {
        Assert.Equal(expected, ControllerPoller.IsTriggerDown((byte)raw, wasDown));
    }

    [Fact]
    public void ComputeHoldRamp_RampSecondsZeroOrNegative_AlwaysFullSpeed()
    {
        Assert.Equal(1.0, ControllerPoller.ComputeHoldRamp(0.0, 0.0));
        Assert.Equal(1.0, ControllerPoller.ComputeHoldRamp(5.0, 0.0));
        Assert.Equal(1.0, ControllerPoller.ComputeHoldRamp(0.0, -1.0));
    }

    [Fact]
    public void ComputeHoldRamp_AtZeroHeldSeconds_StartsNearButBelowFullSpeed()
    {
        double ramp = ControllerPoller.ComputeHoldRamp(0.0, 1.0);

        Assert.True(ramp is > 0.0 and < 0.5, $"expected a slow start, got {ramp}");
    }

    [Fact]
    public void ComputeHoldRamp_AtMidpoint_IsHalfSpeed()
    {
        const double rampSeconds = 1.0;
        double ramp = ControllerPoller.ComputeHoldRamp(rampSeconds / 2.0, rampSeconds);

        Assert.Equal(0.5, ramp, precision: 6);
    }

    [Fact]
    public void ComputeHoldRamp_WellPastRampSeconds_ApproachesFullSpeed()
    {
        double ramp = ControllerPoller.ComputeHoldRamp(10.0, 1.0);

        Assert.True(ramp > 0.99, $"expected near-full speed, got {ramp}");
    }

    [Fact]
    public void ComputeHoldRamp_IsMonotonicallyIncreasingWithHeldTime()
    {
        const double rampSeconds = 0.5;
        double previous = 0.0;

        for (double held = 0.0; held <= rampSeconds * 2; held += 0.05)
        {
            double ramp = ControllerPoller.ComputeHoldRamp(held, rampSeconds);
            Assert.True(ramp >= previous, $"ramp decreased at held={held}: {ramp} < {previous}");
            previous = ramp;
        }
    }

    [Fact]
    public void ComputeSector_BelowDeadZone_ReturnsNegativeOne()
    {
        Assert.Equal(-1, ControllerPoller.ComputeSector(0, 0, deadZone: 6000, current: -1));
        Assert.Equal(-1, ControllerPoller.ComputeSector(100, 100, deadZone: 6000, current: -1));
    }

    // Regression: with the deadzone at 0 the resting stick picked a sector.
    [Fact]
    public void ComputeSector_CentredStickWithZeroDeadZone_ReturnsNegativeOne()
    {
        Assert.Equal(-1, ControllerPoller.ComputeSector(0, 0, deadZone: 0, current: -1));
    }

    // Regression: with the deadzone at 0 the resting stick scrolled down every 200ms.
    [Fact]
    public void TryScroll_CentredStickWithZeroDeadZone_DoesNotScroll()
    {
        long lastTick = 0;

        Assert.Equal(0, ControllerPoller.TryScroll(0, deadZone: 0, now: 10_000, ref lastTick));
    }

    [Theory]
    [InlineData(32767, 120)]
    [InlineData(-32768, -120)]
    public void TryScroll_FullDeflection_ScrollsOneNotchInThatDirection(int axis, int expected)
    {
        long lastTick = 0;

        Assert.Equal(expected, ControllerPoller.TryScroll(axis, deadZone: 4000, now: 10_000, ref lastTick));
    }

    // Regression: just past the deadzone (where drift sits) the delta jumped to a full notch.
    [Fact]
    public void TryScroll_JustPastDeadZone_ScrollsNoMoreThanAFurtherPush()
    {
        long nearTick = 0;
        long furtherTick = 0;

        int near = ControllerPoller.TryScroll(-4001, deadZone: 4000, now: 10_000, ref nearTick);
        int further = ControllerPoller.TryScroll(-6000, deadZone: 4000, now: 10_000, ref furtherTick);

        Assert.InRange(near, further, -1);
    }

    [Fact]
    public void TryScroll_InsideDeadZone_DoesNotScroll()
    {
        long lastTick = 0;

        Assert.Equal(0, ControllerPoller.TryScroll(-3999, deadZone: 4000, now: 10_000, ref lastTick));
    }

    [Fact]
    public void ComputeSector_ExactlyAtDeadZoneBoundary_IsNotGated()
    {
        // magSq == deadZone^2 should count as past the deadzone (the check is strictly "<").
        Assert.NotEqual(-1, ControllerPoller.ComputeSector(6000, 0, deadZone: 6000, current: -1));
    }

    [Theory]
    [InlineData(0, 32767, 0)]     // straight up
    [InlineData(-32767, 0, 2)]    // straight left
    [InlineData(0, -32767, 4)]    // straight down
    [InlineData(32767, 0, 6)]     // straight right
    public void ComputeSector_CardinalDirections_ReturnExpectedSector(short lx, short ly, int expectedSector)
    {
        Assert.Equal(expectedSector, ControllerPoller.ComputeSector(lx, ly, deadZone: 6000, current: -1));
    }

    [Theory]
    [InlineData(short.MinValue, short.MinValue, 3)] // full down-left
    [InlineData(short.MinValue, short.MaxValue, 1)] // full up-left
    [InlineData(short.MaxValue, short.MinValue, 5)] // full down-right
    public void ComputeSector_FullyDeflectedCorner_ReturnsTheDiagonalSector(short lx, short ly, int expectedSector)
    {
        Assert.Equal(expectedSector, ControllerPoller.ComputeSector(lx, ly, deadZone: 6000, current: -1));
    }

    // Degrees count anticlockwise from straight up, as the sectors do; sector 0 ends at 22.5.
    [Theory]
    [InlineData(24, 0, 0)] // just past the edge: held
    [InlineData(24, 1, 1)] // the same spot coming from the next sector
    [InlineData(24, -1, 1)] // nothing selected yet: plain geometry
    [InlineData(29, 0, 1)] // clearly past the edge
    [InlineData(21, 1, 1)]
    [InlineData(16, 1, 0)]
    [InlineData(336, 0, 0)] // across the wrap at 0
    [InlineData(331, 0, 7)]
    [InlineData(180, 0, 4)] // a jump across the wheel is never held back
    public void ComputeSector_NearABoundary_KeepsTheCurrentSectorUntilClearlyPast(int degrees, int current, int expected)
    {
        double rad = (90 + degrees) * Math.PI / 180.0;
        short lx = (short)(20000 * Math.Cos(rad));
        short ly = (short)(20000 * Math.Sin(rad));

        Assert.Equal(expected, ControllerPoller.ComputeSector(lx, ly, deadZone: 6000, current));
    }

    [Fact]
    public async Task SoundOutputCombo_NobodyListens_StillSwitches()
    {
        var switched = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var outputs = new FakeSoundOutputs { Default = "desk", DefaultSet = switched.SetResult };
        outputs.Devices.AddRange([new SoundOutput("desk", "Desk"), new SoundOutput("tv", "TV")]);
        using var poller = TestPoller.Create(soundOutputs: outputs);

        poller.ProcessButtons(new PadState { IsConnected = true, RightTrigger = 255, Buttons = PadButtons.DPadUp });

        Assert.Equal("tv", await switched.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
    }

    // Nothing on screen would say that the mouse now types instead.
    [Fact]
    public void LeftStickClick_NothingShowsTheWheel_KeepsTheMouse()
    {
        var input = new FakeDesktopInput();
        using var poller = TestPoller.Create(input: input, showsKeyboardWheel: false);

        poller.ProcessButtons(new PadState { IsConnected = true, Buttons = PadButtons.LeftThumb });
        poller.ProcessButtons(new PadState { IsConnected = true, Buttons = PadButtons.A });

        Assert.False(poller.KeyboardMode);
        Assert.Equal([new InputEvent(InputAction.LeftDown)], Assert.Single(input.Batches));
    }

    // 16 degrees left of straight up is inside sector 0, 24 just past its edge.
    [Fact]
    public void ProcessKeyboardMode_StickDriftsJustPastTheEdge_KeepsTheSelection()
    {
        using var poller = TestPoller.Create();
        poller.ProcessKeyboardMode(new PadState { IsConnected = true, LeftThumbX = -5513, LeftThumbY = 19225 });

        poller.ProcessKeyboardMode(new PadState { IsConnected = true, LeftThumbX = -8135, LeftThumbY = 18271 });

        Assert.Equal(0, poller.CurrentSector);
    }

    // The centred stick says "nothing" on every one of these ticks, which must not reset the finger's selection.
    [Fact]
    public void ProcessKeyboardMode_FingerDriftsJustPastTheEdge_KeepsTheSelection()
    {
        using var poller = TestPoller.Create();
        poller.ProcessKeyboardMode(new PadState { IsConnected = true, TouchActive = true, TouchX = 0.5f, TouchY = 0.1f });

        poller.ProcessKeyboardMode(new PadState { IsConnected = true, TouchActive = true, TouchX = 0.337f, TouchY = 0.135f });

        Assert.Equal(0, poller.CurrentSector);
    }

    [Fact]
    public void ComputeSector_StickLetGo_DropsTheCurrentSector() =>
        Assert.Equal(-1, ControllerPoller.ComputeSector(0, 100, deadZone: 6000, current: 0));

    [Fact]
    public void ComputeSector_AlwaysReturnsAValidSectorOrNegativeOne()
    {
        for (int angle = 0; angle < 360; angle += 5)
        {
            double rad = angle * Math.PI / 180.0;
            short lx = (short)(20000 * Math.Cos(rad));
            short ly = (short)(20000 * Math.Sin(rad));

            int sector = ControllerPoller.ComputeSector(lx, ly, deadZone: 6000, current: -1);

            Assert.True(sector is -1 or (>= 0 and < 8), $"angle={angle} produced out-of-range sector {sector}");
        }
    }

    [Fact]
    public void DebounceButtons_FirstReading_IsNotTrustedYet()
    {
        using var poller = TestPoller.Create();

        PadButtons result = poller.DebounceButtons(PadButtons.A);

        Assert.Equal(PadButtons.None, result);
    }

    [Fact]
    public void DebounceButtons_TwoConsecutiveIdenticalReadings_BecomesStable()
    {
        using var poller = TestPoller.Create();

        poller.DebounceButtons(PadButtons.A);
        PadButtons result = poller.DebounceButtons(PadButtons.A);

        Assert.Equal(PadButtons.A, result);
    }

    [Fact]
    public void DebounceButtons_SingleTickFlicker_DoesNotDisturbAnAlreadyStableValue()
    {
        using var poller = TestPoller.Create();
        poller.DebounceButtons(PadButtons.A);
        poller.DebounceButtons(PadButtons.A); // now stable at A

        // A one-tick blip to B, immediately back to A, never repeats B twice in a row - the
        // debounced value should never have visibly changed.
        PadButtons duringFlicker = poller.DebounceButtons(PadButtons.B);
        PadButtons afterFlicker = poller.DebounceButtons(PadButtons.A);

        Assert.Equal(PadButtons.A, duringFlicker);
        Assert.Equal(PadButtons.A, afterFlicker);
    }

    [Fact]
    public void DebounceButtons_SustainedChange_EventuallyBecomesStable()
    {
        using var poller = TestPoller.Create();
        poller.DebounceButtons(PadButtons.A);
        poller.DebounceButtons(PadButtons.A); // stable at A

        poller.DebounceButtons(PadButtons.B);
        PadButtons result = poller.DebounceButtons(PadButtons.B); // B held for 2 consecutive polls

        Assert.Equal(PadButtons.B, result);
    }

    [Fact]
    public void Reconnect_ButtonHeldAtDropThenReleased_IsNotReportedAgain()
    {
        using var poller = TestPoller.Create();
        poller.FilterButtons(PadButtons.A);
        poller.FilterButtons(PadButtons.A); // stable at A

        poller.HandlePadLost();

        Assert.Equal(PadButtons.None, poller.FilterButtons(PadButtons.None));
    }

    [Fact]
    public void Reconnect_ButtonHeldThroughTheDrop_IsIgnoredUntilReleased()
    {
        using var poller = TestPoller.Create();
        poller.FilterButtons(PadButtons.B);
        poller.FilterButtons(PadButtons.B);

        poller.HandlePadLost();
        PadButtons first = poller.FilterButtons(PadButtons.B);
        PadButtons second = poller.FilterButtons(PadButtons.B);
        poller.FilterButtons(PadButtons.None);
        poller.FilterButtons(PadButtons.None);
        poller.FilterButtons(PadButtons.B);
        PadButtons pressedAgain = poller.FilterButtons(PadButtons.B);

        Assert.Equal(PadButtons.None, first);
        Assert.Equal(PadButtons.None, second);
        Assert.Equal(PadButtons.B, pressedAgain);
    }

    [Fact]
    public void ProcessTouchpad_TwoFingers_EmitsWheelEventsWithoutMovingCursor()
    {
        var input = new FakeDesktopInput();
        using var poller = TestPoller.Create(input: input);

        poller.ProcessTouchpad(new PadState
        {
            IsConnected = true,
            TouchActive = true, TouchX = 0.3f, TouchY = 0.6f,
            Touch2Active = true, Touch2X = 0.5f, Touch2Y = 0.6f,
        });
        poller.ProcessTouchpad(new PadState
        {
            IsConnected = true,
            TouchActive = true, TouchX = 0.4f, TouchY = 0.4f,
            Touch2Active = true, Touch2X = 0.6f, Touch2Y = 0.4f,
        });

        Assert.Empty(input.CursorSteps);
        var events = input.Batches.SelectMany(b => b).ToArray();
        Assert.Contains(events, e => e.Action == InputAction.ScrollVertical && e.Delta > 0);
        Assert.Contains(events, e => e.Action == InputAction.ScrollHorizontal && e.Delta > 0);
    }

    [Fact]
    public void ProcessTouchpad_PadLostMidScroll_ReleasesHeldClickAndDoesNotJumpOnReturn()
    {
        var input = new FakeDesktopInput();
        using var poller = TestPoller.Create(input: input);

        var scrollingPressed = new PadState
        {
            IsConnected = true,
            Buttons = PadButtons.TouchpadClick,
            TouchActive = true, TouchX = 0.3f, TouchY = 0.5f,
            Touch2Active = true, Touch2X = 0.5f, Touch2Y = 0.5f,
        };
        poller.ProcessTouchpad(scrollingPressed);
        poller.ProcessButtons(scrollingPressed);

        // Pad drops out mid-scroll while pressed: left button must be released.
        poller.HandlePadLost();
        Assert.Contains(input.Batches.SelectMany(b => b), e => e.Action == InputAction.LeftUp);
        input.Batches.Clear();
        input.CursorSteps.Clear();

        // Pad comes back with fingers at a different spot: anchors without jumping.
        poller.ProcessTouchpad(new PadState
        {
            IsConnected = true,
            TouchActive = true, TouchX = 0.1f, TouchY = 0.9f,
            Touch2Active = true, Touch2X = 0.2f, Touch2Y = 0.9f,
        });

        Assert.Empty(input.Batches);
        Assert.Empty(input.CursorSteps);
    }

    [Fact]
    public void ProcessTouchpad_OtherInputBlocksSecondFingerUntilLift()
    {
        var input = new FakeDesktopInput();
        using var poller = TestPoller.Create(input: input);

        // Second finger down while a button is held: gated out.
        poller.ProcessTouchpad(new PadState
        {
            IsConnected = true,
            Buttons = PadButtons.A,
            TouchActive = true, TouchX = 0.3f, TouchY = 0.5f,
            Touch2Active = true, Touch2X = 0.5f, Touch2Y = 0.5f,
        });
        // Button released, fingers still down and moving: stays blocked until all fingers lift.
        poller.ProcessTouchpad(new PadState
        {
            IsConnected = true,
            TouchActive = true, TouchX = 0.3f, TouchY = 0.2f,
            Touch2Active = true, Touch2X = 0.5f, Touch2Y = 0.2f,
        });

        Assert.Empty(input.Batches);
        Assert.Empty(input.CursorSteps);
    }
}
