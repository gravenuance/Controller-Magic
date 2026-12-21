using System.Text;
using Xunit;

namespace ControllerMagic.Tests;

public class MultiStringTests
{
    [Fact]
    public void Encode_EndsEachEntryAndTheListWithANull() =>
        Assert.Equal("a\0bc\0\0", Encoding.Unicode.GetString(MultiString.Encode(["a", "bc"])));

    [Fact]
    public void Encode_EmptyEntry_IsRefusedRatherThanCuttingTheListShort() =>
        Assert.Throws<ArgumentException>(() => MultiString.Encode(["a", "", "b"]));

    [Theory]
    [InlineData("a\0bc\0\0", new[] { "a", "bc" })]
    [InlineData("a\0\0left over", new[] { "a" })]
    [InlineData("a\0unterminated", new[] { "a", "unterminated" })]
    [InlineData("\0", new string[0])]
    [InlineData("", new string[0])]
    public void Decode_ReadsUpToTheEndOfTheList(string text, string[] expected) =>
        Assert.Equal(expected, MultiString.Decode(Encoding.Unicode.GetBytes(text)));
}
