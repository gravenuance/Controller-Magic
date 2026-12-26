using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class StickMathTests
{
    [Fact]
    public void Magnitude_FullyDeflectedCorner_IsFiniteAndPastFullScale()
    {
        double magnitude = StickMath.Magnitude(short.MinValue, short.MinValue);

        Assert.Equal(32768 * Math.Sqrt(2), magnitude, precision: 6);
    }
}
