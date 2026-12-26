using System.Runtime.CompilerServices;
using Xunit;

namespace ControllerMagic.Tests;

public class EvdevTests
{
    private static readonly VirtualKey[] AllKeys = [.. Enum.GetValues<VirtualKey>().Where(key => key != VirtualKey.None)];

    [Fact]
    public void Event_HasTheKernelsSize() => Assert.Equal(24, Unsafe.SizeOf<EvdevEvent>());

    // The kernel numbers each row of a US keyboard from left to right.
    [Theory]
    [InlineData("1234567890", 2)]
    [InlineData("QWERTYUIOP", 16)]
    [InlineData("ASDFGHJKL", 30)]
    [InlineData("ZXCVBNM", 44)]
    internal void KeyCode_FollowsTheKeyboardsRows(string row, int first)
    {
        // Windows' code for a letter or digit is its character.
        var codes = row.Select(character => (int)Evdev.KeyCode((VirtualKey)character));

        Assert.Equal(Enumerable.Range(first, row.Length), codes);
    }

    [Fact]
    public void KeyCode_EveryKeyHasItsOwn() =>
        Assert.Equal(AllKeys.Length, AllKeys.Select(Evdev.KeyCode).Distinct().Count());

    [Fact]
    public void KeyCode_None_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Evdev.KeyCode(VirtualKey.None));

    // udev's own test for a keyboard: codes 1 (Esc) to 31 (S), all of them.
    [Fact]
    public void Device_HasEveryKeyUdevWantsOfAKeyboard() =>
        Assert.Empty(Enumerable.Range(1, 31).Except(UinputDevice.Keys().Select(key => (int)key)));

    [Fact]
    public void Device_CanPressEveryKeyTheAppUses() =>
        Assert.Empty(AllKeys.Select(Evdev.KeyCode).Except(UinputDevice.Keys()));
}
