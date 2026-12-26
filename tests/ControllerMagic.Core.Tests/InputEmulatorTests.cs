using Xunit;

namespace ControllerMagic.Tests;

public class InputEmulatorTests
{
    private readonly FakeDesktopInput _sink = new();
    private readonly InputEmulator _input;

    public InputEmulatorTests()
    {
        _input = new InputEmulator(_sink);
    }

    [Fact]
    public void SetLeftButtonState_RejectedPress_IsSentAgainNextTime()
    {
        _sink.Reject = true;
        _input.SetLeftButtonState(true);
        _sink.Reject = false;
        _input.SetLeftButtonState(true);

        Assert.Equal(2, _sink.Batches.Count);
        Assert.All(_sink.Batches, b => Assert.Equal([new InputEvent(InputAction.LeftDown)], b));
    }

    [Fact]
    public void SetLeftButtonState_RejectedRelease_IsSentAgainNextTime()
    {
        _input.SetLeftButtonState(true);
        _sink.Reject = true;
        _input.SetLeftButtonState(false);
        _sink.Reject = false;
        _input.SetLeftButtonState(false);

        Assert.Equal(3, _sink.Batches.Count);
        Assert.Equal([new InputEvent(InputAction.LeftUp)], _sink.Batches[2]);
    }

    [Fact]
    public void SetLeftButtonState_AcceptedPress_IsNotRepeated()
    {
        _input.SetLeftButtonState(true);
        _input.SetLeftButtonState(true);

        Assert.Single(_sink.Batches);
    }

    [Fact]
    public void SendKey_PressesAndReleasesInOneBatch()
    {
        _input.SendKey(VirtualKey.Escape);

        Assert.Equal(
            [new(InputAction.KeyDown, VirtualKey.Escape), new(InputAction.KeyUp, VirtualKey.Escape)],
            Assert.Single(_sink.Batches));
    }

    [Fact]
    public void Clicks_PressAndReleaseTheirOwnButtonInOneBatch()
    {
        _input.LeftClick();
        _input.RightClick();

        Assert.Equal(2, _sink.Batches.Count);
        Assert.Equal([new(InputAction.LeftDown), new(InputAction.LeftUp)], _sink.Batches[0]);
        Assert.Equal([new(InputAction.RightDown), new(InputAction.RightUp)], _sink.Batches[1]);
    }

    [Fact]
    public void SendKeyWithModifier_SendsModifierAndKeyAsOneBatch()
    {
        _input.SendKeyWithModifier(VirtualKey.Shift, VirtualKey.Left);

        Assert.Equal(
            [
                new(InputAction.KeyDown, VirtualKey.Shift),
                new(InputAction.KeyDown, VirtualKey.Left),
                new(InputAction.KeyUp, VirtualKey.Left),
                new(InputAction.KeyUp, VirtualKey.Shift),
            ],
            Assert.Single(_sink.Batches));
    }

    [Fact]
    public void LeftClickWithModifier_SendsModifierAndClickAsOneBatch()
    {
        _input.LeftClickWithModifier(VirtualKey.Control);

        Assert.Equal(
            [
                new(InputAction.KeyDown, VirtualKey.Control),
                new(InputAction.LeftDown),
                new(InputAction.LeftUp),
                new(InputAction.KeyUp, VirtualKey.Control),
            ],
            Assert.Single(_sink.Batches));
    }

    [Fact]
    public void MouseWheel_SendsTheSignedDeltaOnItsOwnAxis()
    {
        _input.MouseWheelVertical(-120);
        _input.MouseWheelHorizontal(40);

        Assert.Equal(2, _sink.Batches.Count);
        Assert.Equal([new InputEvent(InputAction.ScrollVertical, Delta: -120)], _sink.Batches[0]);
        Assert.Equal([new InputEvent(InputAction.ScrollHorizontal, Delta: 40)], _sink.Batches[1]);
    }

    // Regression: absolute SendInput moves landed 1px up/left most of the time, and each move
    // started from there, so a slight push right crept upwards.
    [Fact]
    public void MoveMouse_PutsTheCursorExactlyOnTheCursorPlusTheStep()
    {
        _sink.CursorPosition = new Point(500, 300);

        _input.MoveMouse(1, -1);

        Assert.Equal([new Point(501, 299)], _sink.CursorPositionsSet);
        Assert.Empty(_sink.Batches);
    }

    [Fact]
    public void MoveMouse_PastTheVirtualScreensEdge_StopsAtTheEdge()
    {
        _sink.VirtualScreen = new Rectangle(-1920, -200, 3840, 1280);
        _sink.CursorPosition = new Point(1915, -195);

        _input.MoveMouse(50, -50);

        Assert.Equal([new Point(1919, -200)], _sink.CursorPositionsSet);
    }

    [Fact]
    public void MoveMouse_KeepsTheDisplayAwake()
    {
        _input.MoveMouse(3, 4);

        Assert.Equal(1, _sink.KeepDisplayAwakeCalls);
    }
}
