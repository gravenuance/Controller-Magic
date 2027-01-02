using ControllerMagic;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

public class TouchpadMouseTests
{
    private const float PixelsPerPadWidth = 1000f;
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(8);

    private readonly FakeTimeProvider _clock = new();
    private readonly TouchpadMouse _touchpad;

    public TouchpadMouseTests() => _touchpad = new TouchpadMouse(_clock);

    private TouchpadMouseOutput Touch(float x, float y, bool pressed = false) =>
        _touchpad.Update(new TouchFinger(true, x, y), default, pressed, PixelsPerPadWidth);

    private TouchpadMouseOutput TouchSecondOnly(float x, float y, bool pressed = false) =>
        _touchpad.Update(default, new TouchFinger(true, x, y), pressed, PixelsPerPadWidth);

    private TouchpadMouseOutput TouchBoth(float x1, float y1, float x2, float y2, bool pressed = false) =>
        _touchpad.Update(new TouchFinger(true, x1, y1), new TouchFinger(true, x2, y2), pressed, PixelsPerPadWidth);

    private TouchpadMouseOutput Lift(bool pressed = false) =>
        _touchpad.Update(default, default, pressed, PixelsPerPadWidth);

    private void HoldStill(float x, float y, TimeSpan duration)
    {
        for (var held = TimeSpan.Zero; held < duration; held += Tick)
        {
            _clock.Advance(Tick);
            Touch(x, y);
        }
    }

    [Fact]
    public void QuickTap_LeftClicksOnLift()
    {
        Touch(0.5f, 0.5f);
        _clock.Advance(TimeSpan.FromMilliseconds(100));

        Assert.Equal(TouchClick.Left, Lift().Click);
    }

    [Fact]
    public void TwoQuickTaps_LeftClickTwiceForADoubleClick()
    {
        Touch(0.5f, 0.5f);
        _clock.Advance(TimeSpan.FromMilliseconds(80));
        var first = Lift();
        _clock.Advance(TimeSpan.FromMilliseconds(80));
        Touch(0.5f, 0.5f);
        _clock.Advance(TimeSpan.FromMilliseconds(80));
        var second = Lift();

        Assert.Equal(TouchClick.Left, first.Click);
        Assert.Equal(TouchClick.Left, second.Click);
    }

    [Fact]
    public void TapHeldPastTapLimit_DoesNotClick()
    {
        Touch(0.5f, 0.5f);
        HoldStill(0.5f, 0.5f, TouchpadMouse.TapMaxDuration + Tick);

        Assert.Equal(TouchClick.None, Lift().Click);
    }

    [Fact]
    public void Swipe_MovesCursorWithoutClicking()
    {
        Touch(0.2f, 0.5f);
        _clock.Advance(Tick);
        var move = Touch(0.3f, 0.5f);
        _clock.Advance(Tick);

        Assert.Equal(100, move.Dx);
        Assert.Equal(0, move.Dy);
        Assert.Equal(TouchClick.None, Lift().Click);
    }

    [Fact]
    public void FirstContact_DoesNotJumpTheCursor()
    {
        var first = Touch(0.9f, 0.9f);

        Assert.Equal(0, first.Dx);
        Assert.Equal(0, first.Dy);
    }

    [Fact]
    public void VerticalSlide_IsScaledToThePadsShorterHeight()
    {
        Touch(0.5f, 0.2f);
        var move = Touch(0.5f, 0.4f);

        Assert.Equal(0, move.Dx);
        Assert.Equal((int)(0.2f * TouchpadMouse.PadAspect * PixelsPerPadWidth), move.Dy);
    }

    [Fact]
    public void SlowSlide_AccumulatesSubPixelSteps()
    {
        // Power-of-two steps are exact in float: 16 steps of 1000/2048 px add up to 7.8 px.
        const float step = 1f / 2048;
        Touch(0.5f, 0.5f);
        int total = 0;
        for (int i = 1; i <= 16; i++)
            total += Touch(0.5f + i * step, 0.5f).Dx;

        Assert.Equal(7, total);
    }

    [Fact]
    public void HoldStill_RightClicksOnceAtLongPress()
    {
        Touch(0.5f, 0.5f);
        int rightClicks = 0;
        for (var held = TimeSpan.Zero; held < TouchpadMouse.LongPressDuration * 2; held += Tick)
        {
            _clock.Advance(Tick);
            if (Touch(0.5f, 0.5f).Click == TouchClick.Right)
                rightClicks++;
        }

        Assert.Equal(1, rightClicks);
        Assert.Equal(TouchClick.None, Lift().Click);
    }

    [Fact]
    public void HoldAfterMoving_DoesNotRightClick()
    {
        Touch(0.2f, 0.5f);
        Touch(0.4f, 0.5f);

        var clicks = new List<TouchClick>();
        for (var held = TimeSpan.Zero; held < TouchpadMouse.LongPressDuration * 2; held += Tick)
        {
            _clock.Advance(Tick);
            clicks.Add(Touch(0.4f, 0.5f).Click);
        }

        Assert.DoesNotContain(TouchClick.Right, clicks);
    }

    [Fact]
    public void PressingThePad_HoldsLeftWithoutTapOrLongPress()
    {
        Touch(0.5f, 0.5f);
        var held = Touch(0.5f, 0.5f, pressed: true);
        HoldStillPressed(TouchpadMouse.LongPressDuration * 2, out bool rightClicked);
        var release = Touch(0.5f, 0.5f);
        var lift = Lift();

        Assert.True(held.HoldLeft);
        Assert.False(rightClicked);
        Assert.False(release.HoldLeft);
        Assert.Equal(TouchClick.None, lift.Click);
    }

    private void HoldStillPressed(TimeSpan duration, out bool rightClicked)
    {
        rightClicked = false;
        for (var held = TimeSpan.Zero; held < duration; held += Tick)
        {
            _clock.Advance(Tick);
            rightClicked |= Touch(0.5f, 0.5f, pressed: true).Click == TouchClick.Right;
        }
    }

    [Fact]
    public void PressAndSlide_DragsWhileHoldingLeft()
    {
        Touch(0.2f, 0.5f, pressed: true);
        var drag = Touch(0.3f, 0.5f, pressed: true);

        Assert.True(drag.HoldLeft);
        Assert.Equal(100, drag.Dx);
    }

    [Fact]
    public void Reset_MidTouch_DropsThePendingTap()
    {
        Touch(0.5f, 0.5f);
        _touchpad.Reset();

        Assert.Equal(TouchClick.None, Lift().Click);
    }

    [Fact]
    public void NoTouch_DoesNothing()
    {
        var idle = Lift();

        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), idle);
    }

    [Fact]
    public void TwoFingers_VerticalSlide_ScrollsUpAndDownWithoutMovingCursor()
    {
        var start = TouchBoth(0.3f, 0.5f, 0.5f, 0.5f);
        var up = TouchBoth(0.3f, 0.3f, 0.5f, 0.3f);
        var down = TouchBoth(0.3f, 0.6f, 0.5f, 0.6f);

        int expectedUp = (int)(0.2f * TouchpadMouse.PadAspect * PixelsPerPadWidth);
        int expectedDown = -(int)(0.3f * TouchpadMouse.PadAspect * PixelsPerPadWidth);

        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), start);
        Assert.Equal((0, 0, 0, expectedUp), (up.Dx, up.Dy, up.ScrollX, up.ScrollY));
        Assert.Equal((0, 0, 0, expectedDown), (down.Dx, down.Dy, down.ScrollX, down.ScrollY));
    }

    [Fact]
    public void TwoFingers_HorizontalSlide_ScrollsRightAndLeftWithoutMovingCursor()
    {
        TouchBoth(0.25f, 0.5f, 0.5f, 0.5f);
        var right = TouchBoth(0.375f, 0.5f, 0.625f, 0.5f);
        var left = TouchBoth(0.125f, 0.5f, 0.375f, 0.5f);

        Assert.Equal((0, 0, 125, 0), (right.Dx, right.Dy, right.ScrollX, right.ScrollY));
        Assert.Equal((0, 0, -250, 0), (left.Dx, left.Dy, left.ScrollX, left.ScrollY));
    }

    [Fact]
    public void TwoFingers_DiagonalSlide_ScrollsBothAxesTogether()
    {
        TouchBoth(0.25f, 0.625f, 0.5f, 0.625f);
        var diag = TouchBoth(0.375f, 0.375f, 0.625f, 0.375f);

        Assert.Equal((0, 0), (diag.Dx, diag.Dy));
        Assert.Equal(125, diag.ScrollX);
        Assert.Equal((int)(0.25f * TouchpadMouse.PadAspect * PixelsPerPadWidth), diag.ScrollY);
    }

    [Fact]
    public void TwoFingers_SwappedOrder_ProducesIdenticalScroll()
    {
        var padA = new TouchpadMouse(new FakeTimeProvider());
        var padB = new TouchpadMouse(new FakeTimeProvider());

        var f1Start = new TouchFinger(true, 0.2f, 0.6f);
        var f2Start = new TouchFinger(true, 0.7f, 0.4f);
        var f1End = new TouchFinger(true, 0.35f, 0.45f);
        var f2End = new TouchFinger(true, 0.85f, 0.25f);

        padA.Update(f1Start, f2Start, padPressed: false, PixelsPerPadWidth);
        padB.Update(f2Start, f1Start, padPressed: false, PixelsPerPadWidth);

        var outA = padA.Update(f1End, f2End, padPressed: false, PixelsPerPadWidth);
        var outB = padB.Update(f2End, f1End, padPressed: false, PixelsPerPadWidth);

        Assert.Equal(outA, outB);
        Assert.True(outA.ScrollX > 0 && outA.ScrollY > 0);
    }

    [Fact]
    public void TwoFingers_SmallMovements_AccumulateInsteadOfRoundingAway()
    {
        const float step = 1f / 2048;
        TouchBoth(0.3f, 0.5f, 0.5f, 0.5f);

        int totalX = 0;
        int totalY = 0;
        for (int i = 1; i <= 16; i++)
        {
            var stepOut = TouchBoth(0.3f + i * step, 0.5f - i * step, 0.5f + i * step, 0.5f - i * step);
            totalX += stepOut.ScrollX;
            totalY += stepOut.ScrollY;
        }

        Assert.Equal(7, totalX);
        Assert.Equal((int)(16 * step * TouchpadMouse.PadAspect * PixelsPerPadWidth), totalY);
    }

    [Fact]
    public void SecondFingerLandingMidSlide_StopsCursorImmediatelyWithoutClickOrJump()
    {
        Touch(0.2f, 0.5f);
        var slide = Touch(0.3f, 0.5f);
        var secondLands = TouchBoth(0.3f, 0.5f, 0.8f, 0.9f);
        var scroll = TouchBoth(0.3f, 0.4f, 0.8f, 0.8f);

        Assert.Equal(100, slide.Dx);
        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), secondLands);
        Assert.Equal((0, 0), (scroll.Dx, scroll.Dy));
        Assert.True(scroll.ScrollY > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneFingerLiftsMidScroll_StopsScrollingAndWaitsForAllFingersUp(bool firstStaysDown)
    {
        TouchBoth(0.3f, 0.5f, 0.6f, 0.5f);
        TouchBoth(0.3f, 0.4f, 0.6f, 0.4f);

        // One finger lifts, the other moves around, then lifts too.
        var afterLift = firstStaysDown ? Touch(0.3f, 0.4f) : TouchSecondOnly(0.6f, 0.4f);
        var remainingMoves = firstStaysDown ? Touch(0.5f, 0.7f) : TouchSecondOnly(0.8f, 0.7f);
        var allUp = Lift();

        // Next fresh single-finger touch resumes pointing cleanly from its own position.
        var freshLand = Touch(0.2f, 0.5f);
        var freshMove = Touch(0.3f, 0.5f);

        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), afterLift);
        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), remainingMoves);
        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), allUp);
        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), freshLand);
        Assert.Equal(100, freshMove.Dx);
    }

    [Fact]
    public void SecondFingerReturnsAfterLifting_ResumesScrollingWithoutJump()
    {
        TouchBoth(0.3f, 0.5f, 0.6f, 0.5f);
        TouchBoth(0.3f, 0.4f, 0.6f, 0.4f);
        Touch(0.3f, 0.4f); // second lifts -> waiting for all up

        var secondBack = TouchBoth(0.3f, 0.4f, 0.8f, 0.8f);
        var scrollAgain = TouchBoth(0.3f, 0.3f, 0.8f, 0.7f);

        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), secondBack);
        Assert.True(scrollAgain.ScrollY > 0);
    }

    [Fact]
    public void BothFingersLift_EmitsNoClickOrJump()
    {
        TouchBoth(0.3f, 0.5f, 0.6f, 0.5f);
        _clock.Advance(TimeSpan.FromMilliseconds(50));
        var lifted = Lift();

        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), lifted);
    }

    [Fact]
    public void SecondFingerOnlyBrushes_SuppressesTapClickAndCursorJump()
    {
        Touch(0.5f, 0.5f);
        _clock.Advance(Tick);
        var brush = TouchBoth(0.5f, 0.5f, 0.7f, 0.5f);
        _clock.Advance(Tick);
        var afterBrush = Touch(0.55f, 0.5f);
        _clock.Advance(Tick);
        var lift = Lift();

        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), brush);
        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), afterBrush);
        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), lift);
    }

    [Fact]
    public void PressingThePadWhileScrolling_StillHoldsLeftWithoutTapOrLongPress()
    {
        TouchBoth(0.3f, 0.5f, 0.5f, 0.5f);
        var scrollPressed = TouchBoth(0.3f, 0.4f, 0.5f, 0.4f, pressed: true);
        _clock.Advance(TouchpadMouse.LongPressDuration * 2);
        var heldLong = TouchBoth(0.3f, 0.4f, 0.5f, 0.4f, pressed: true);
        var released = TouchBoth(0.3f, 0.4f, 0.5f, 0.4f, pressed: false);
        var lift = Lift();

        Assert.True(scrollPressed.HoldLeft);
        Assert.True(scrollPressed.ScrollY > 0);
        Assert.True(heldLong.HoldLeft);
        Assert.Equal(TouchClick.None, heldLong.Click);
        Assert.False(released.HoldLeft);
        Assert.Equal(TouchClick.None, lift.Click);
    }

    [Fact]
    public void Reset_MidScroll_ClearsStateAndRemaindersForReconnect()
    {
        const float tiny = 1f / 2048;
        TouchBoth(0.3f, 0.5f, 0.5f, 0.5f);
        TouchBoth(0.3f + tiny, 0.5f - tiny, 0.5f + tiny, 0.5f - tiny);

        // Pad drops out mid-scroll, then reconnects with fingers elsewhere.
        _touchpad.Reset();
        var afterReconnect = TouchBoth(0.1f, 0.9f, 0.2f, 0.9f);
        var nextTiny = TouchBoth(0.1f + tiny, 0.9f, 0.2f + tiny, 0.9f);

        Assert.Equal(new TouchpadMouseOutput(0, 0, TouchClick.None, HoldLeft: false), afterReconnect);
        Assert.Equal(0, nextTiny.ScrollX);
    }

    [Fact]
    public void SingleFingerInSecondSlotAlone_StillPointsNormally()
    {
        var land = TouchSecondOnly(0.2f, 0.5f);
        var slide = TouchSecondOnly(0.3f, 0.5f);

        Assert.Equal((0, 0), (land.Dx, land.Dy));
        Assert.Equal(100, slide.Dx);
    }
}
