using System.Runtime.InteropServices;
using Xunit;

namespace ControllerMagic.Tests;

public class Win32DesktopInputTests
{
    [Fact]
    public void Input_HasTheNativeLayoutSendInputChecks()
    {
        // SendInput rejects every event when cbSize isn't sizeof(INPUT): 40 bytes on x64, 28 on x86.
        Assert.Equal(IntPtr.Size == 8 ? 40 : 28, Marshal.SizeOf<INPUT>());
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
