using Xunit;

namespace ControllerMagic.Tests;

public class UinputDesktopInputTests
{
    private const ushort Key = 1;
    private const ushort Relative = 2;

    private readonly List<(int Type, int Code, int Value)[]> _writes = [];
    // How many writes came before each pause, and how long it was.
    private readonly List<(int Writes, TimeSpan Length)> _pauses = [];
    private readonly UinputDesktopInput _input;
    private bool _refuse;

    public UinputDesktopInputTests()
    {
        _input = new UinputDesktopInput(events =>
        {
            if (_refuse)
                throw new IOException("No such device");

            _writes.Add([.. events.ToArray().Select(e => ((int)e.Type, (int)e.Code, e.Value))]);
        }, length => _pauses.Add((_writes.Count, length)));
    }

    private static readonly (int, int, int) Sync = (0, 0, 0);

    [Fact]
    public void MoveCursor_SendsOneRelativeStep()
    {
        _input.MoveCursor(5, -7);

        Assert.Equal([(Relative, 0, 5), (Relative, 1, -7), Sync], Assert.Single(_writes));
    }

    [Fact]
    public void Send_Batch_IsOneWriteWithEachChangeSynced()
    {
        bool sent = _input.Send(
        [
            new(InputAction.KeyDown, VirtualKey.Shift),
            new(InputAction.KeyDown, VirtualKey.Left),
            new(InputAction.KeyUp, VirtualKey.Left),
            new(InputAction.KeyUp, VirtualKey.Shift),
        ]);

        Assert.True(sent);
        Assert.Equal(
            [(Key, 42, 1), Sync, (Key, 105, 1), Sync, (Key, 105, 0), Sync, (Key, 42, 0), Sync],
            Assert.Single(_writes));
        Assert.Empty(_pauses);
    }

    // libinput reports a short click's release 25 ms late, so a Ctrl released at once would be up before it.
    [Fact]
    public void Send_CtrlClick_HoldsCtrlUntilTheDesktopHasSeenTheClickEnd()
    {
        _input.Send(
        [
            new(InputAction.KeyDown, VirtualKey.Control),
            new(InputAction.LeftDown),
            new(InputAction.LeftUp),
            new(InputAction.KeyUp, VirtualKey.Control),
        ]);

        Assert.Equal(2, _writes.Count);
        Assert.Equal([(Key, 29, 1), Sync, (Key, 0x110, 1), Sync, (Key, 0x110, 0), Sync], _writes[0]);
        Assert.Equal([(Key, 29, 0), Sync], _writes[1]);
        var pause = Assert.Single(_pauses);
        Assert.Equal(1, pause.Writes);
        Assert.InRange(pause.Length.TotalMilliseconds, 26, 50);
    }

    [Fact]
    public void Send_PlainClick_DoesNotHoldUpTheLoop()
    {
        _input.Send([new(InputAction.LeftDown), new(InputAction.LeftUp)]);

        Assert.Single(_writes);
        Assert.Empty(_pauses);
    }

    [Fact]
    public void Send_MoreThanFitsOnTheStack_IsStillOneWrite()
    {
        _input.Send([.. Enumerable.Repeat(new InputEvent(InputAction.ScrollVertical, Delta: 120), 5)]);

        Assert.Equal(15, Assert.Single(_writes).Length);
    }

    [Theory]
    [InlineData(InputAction.RightDown, 1)]
    [InlineData(InputAction.RightUp, 0)]
    internal void Send_RightButton_UsesItsOwnCode(InputAction action, int value)
    {
        _input.Send([new(action)]);

        Assert.Equal([(Key, 0x111, value), Sync], Assert.Single(_writes));
    }

    [Theory]
    [InlineData(InputAction.ScrollVertical, 0x0B, 0x08)]
    [InlineData(InputAction.ScrollHorizontal, 0x0C, 0x06)]
    internal void Send_Scroll_ReportsAWholeNotchOnceTheStepsAddUp(InputAction action, int highResAxis, int notchAxis)
    {
        _input.Send([new(action, Delta: -70)]);
        _input.Send([new(action, Delta: -70)]);
        _input.Send([new(action, Delta: -100)]);

        Assert.Equal([(Relative, highResAxis, -70), Sync], _writes[0]);
        Assert.Equal([(Relative, highResAxis, -70), (Relative, notchAxis, -1), Sync], _writes[1]);
        // 20 were left over, so this makes exactly one more.
        Assert.Equal([(Relative, highResAxis, -100), (Relative, notchAxis, -1), Sync], _writes[2]);
    }

    [Fact]
    public void Send_ScrollTurnsAround_StartsTheNotchAgain()
    {
        _input.Send([new(InputAction.ScrollVertical, Delta: -100)]);
        _input.Send([new(InputAction.ScrollVertical, Delta: 119)]);
        _input.Send([new(InputAction.ScrollVertical, Delta: 1)]);

        Assert.Equal([(Relative, 0x0B, 119), Sync], _writes[1]);
        Assert.Equal([(Relative, 0x0B, 1), (Relative, 0x08, 1), Sync], _writes[2]);
    }

    // A release the kernel dropped must not count as sent, or the mouse button would stay held.
    [Fact]
    public void Send_IsFalseWhileTheKernelRefuses()
    {
        _refuse = true;
        Assert.False(_input.Send([new(InputAction.LeftUp)]));

        _refuse = false;
        Assert.True(_input.Send([new(InputAction.LeftUp)]));
    }

    [Fact]
    public void Send_Nothing_WritesNothing()
    {
        Assert.True(_input.Send([]));

        Assert.Empty(_writes);
    }
}
