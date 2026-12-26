using System.Runtime.InteropServices;
using Xunit;

namespace ControllerMagic.Tests;

public class Win32DesktopInputTests
{
    private sealed class FakeCursor : ICursor
    {
        public Point Position { get; init; }

        public Rectangle VirtualScreen { get; init; } = new(0, 0, 1920, 1080);

        public List<Point> Placed { get; } = [];

        public int KeepDisplayAwakeCalls { get; private set; }

        public void Place(Point position) => Placed.Add(position);

        public void KeepDisplayAwake() => KeepDisplayAwakeCalls++;
    }

    private static Win32DesktopInput With(FakeCursor cursor) =>
        new(_ => throw new InvalidOperationException("A cursor move sends no input."), cursor);

    // Regression: absolute SendInput moves landed 1px up/left most of the time, and each move
    // started from there, so a slight push right crept upwards.
    [Fact]
    public void MoveCursor_PutsTheCursorExactlyOnItsPositionPlusTheStep()
    {
        var cursor = new FakeCursor { Position = new Point(500, 300) };

        With(cursor).MoveCursor(1, -1);

        Assert.Equal([new Point(501, 299)], cursor.Placed);
    }

    [Theory]
    [InlineData(1915, -195, 50, -50, 1919, -200)]
    [InlineData(-1915, 1075, -50, 50, -1920, 1079)]
    public void MoveCursor_PastTheVirtualScreensEdge_StopsAtTheEdge(int x, int y, int dx, int dy, int expectedX, int expectedY)
    {
        var cursor = new FakeCursor { Position = new Point(x, y), VirtualScreen = new Rectangle(-1920, -200, 3840, 1280) };

        With(cursor).MoveCursor(dx, dy);

        Assert.Equal([new Point(expectedX, expectedY)], cursor.Placed);
    }

    [Fact]
    public void MoveCursor_KeepsTheDisplayAwake()
    {
        var cursor = new FakeCursor();

        With(cursor).MoveCursor(3, 4);

        Assert.Equal(1, cursor.KeepDisplayAwakeCalls);
    }

    [Fact]
    public void MoveCursor_NoScreenToMoveOn_LeavesTheCursorAlone()
    {
        var cursor = new FakeCursor { VirtualScreen = Rectangle.Empty };

        With(cursor).MoveCursor(3, 4);

        Assert.Empty(cursor.Placed);
    }

    [Fact]
    public void Input_HasTheNativeLayoutSendInputChecks()
    {
        // SendInput rejects every event when cbSize isn't sizeof(INPUT): 40 bytes on x64, 28 on x86.
        Assert.Equal(IntPtr.Size == 8 ? 40 : 28, Marshal.SizeOf<INPUT>());
    }

    // A release Windows dropped must not count as sent, or the mouse button would stay held.
    [Theory]
    [InlineData(0u, false)]
    [InlineData(1u, false)]
    [InlineData(2u, true)]
    public void Send_IsTrueOnlyWhenWindowsInsertedEveryEvent(uint inserted, bool expected)
    {
        var input = new Win32DesktopInput(_ => inserted, new FakeCursor());

        Assert.Equal(expected, input.Send([new(InputAction.LeftDown), new(InputAction.LeftUp)]));
    }

    // Four fit on the stack; five don't.
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void Send_PassesTheBatchOnInOrder(int count)
    {
        INPUT[] sent = [];
        var input = new Win32DesktopInput(inputs =>
        {
            sent = inputs.ToArray();
            return (uint)inputs.Length;
        }, new FakeCursor());
        InputEvent[] batch =
        [
            new(InputAction.KeyDown, VirtualKey.Shift),
            new(InputAction.KeyDown, VirtualKey.Left),
            new(InputAction.KeyUp, VirtualKey.Left),
            new(InputAction.KeyUp, VirtualKey.Shift),
            new(InputAction.KeyDown, VirtualKey.A),
        ];

        input.Send(batch.AsSpan(0, count));

        (ushort, uint)[] expected = [(0x10, 0), (0x25, 0), (0x25, 2), (0x10, 2), (0x41, 0)];
        Assert.Equal(expected[..count], sent.Select(i => (i.U.ki.wVk, i.U.ki.dwFlags)));
    }

    [Theory]
    [InlineData(InputAction.KeyDown, 0u)]
    [InlineData(InputAction.KeyUp, 0x0002u)]
    internal void ToNative_Key_SendsItsVirtualKeyCode(InputAction action, uint expectedFlags)
    {
        var native = Win32DesktopInput.ToNative(new InputEvent(action, VirtualKey.MediaPlayPause));

        Assert.Equal(1u, native.type);
        Assert.Equal(0xB3, native.U.ki.wVk);
        Assert.Equal(expectedFlags, native.U.ki.dwFlags);
    }

    [Theory]
    [InlineData(InputAction.LeftDown, 0x0002u, 0)]
    [InlineData(InputAction.LeftUp, 0x0004u, 0)]
    [InlineData(InputAction.RightDown, 0x0008u, 0)]
    [InlineData(InputAction.RightUp, 0x0010u, 0)]
    [InlineData(InputAction.ScrollVertical, 0x0800u, -120)]
    [InlineData(InputAction.ScrollHorizontal, 0x1000u, 40)]
    internal void ToNative_Mouse_SendsItsFlagAndWheelDelta(InputAction action, uint expectedFlags, int delta)
    {
        var native = Win32DesktopInput.ToNative(new InputEvent(action, Delta: delta));

        Assert.Equal(0u, native.type);
        Assert.Equal(expectedFlags, native.U.mi.dwFlags);
        Assert.Equal(delta, unchecked((int)native.U.mi.mouseData));
    }
}
