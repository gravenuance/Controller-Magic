using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class DriverDependencyTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void ShouldToggleBeEnabled_AllCombinations_MatchesInstalledOrNetworkPolicy(
        bool hidHideInstalled, bool networkAvailable, bool expected)
    {
        var status = new DriverStatus(hidHideInstalled, networkAvailable);

        Assert.Equal(expected, DriverDependency.ShouldToggleBeEnabled(status));
    }
}
