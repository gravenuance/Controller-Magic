using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class AppPathsTests
{
    // An absolute path looks different on each system.
    private static readonly string LocalAppData =
        OperatingSystem.IsWindows() ? @"C:\Users\someone\AppData\Local" : "/home/someone/.local/share";

    private static readonly string Fallback =
        OperatingSystem.IsWindows() ? @"C:\Users\someone\AppData\Local\ControllerMagic" : "/home/someone/.local/share/ControllerMagic";

    private static readonly string Chosen =
        OperatingSystem.IsWindows() ? @"D:\Cache\ControllerMagic" : "/var/cache/ControllerMagic";

    private static ResolvedDirectory Resolve(string? value) =>
        AppPaths.Cache(name => name == AppPaths.CacheDirVariable ? value : null, LocalAppData);

    [Fact]
    public void Cache_VariableSet_UsesIt()
    {
        var result = Resolve(Chosen);

        Assert.Equal(Chosen, result.Path);
        Assert.Null(result.Warning);
    }

    [Fact]
    public void Cache_VariableUnset_FallsBackToLocalAppDataWithoutWarning()
    {
        var result = Resolve(null);

        Assert.Equal(Fallback, result.Path);
        Assert.Null(result.Warning);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Cache_VariableBlank_FallsBackWithoutWarning(string value)
    {
        var result = Resolve(value);

        Assert.Equal(Fallback, result.Path);
        Assert.Null(result.Warning);
    }

    [Fact]
    public void Cache_VariableRelative_FallsBackAndWarns()
    {
        var result = Resolve(@"cache\here");

        Assert.Equal(Fallback, result.Path);
        Assert.Contains(AppPaths.CacheDirVariable, result.Warning, StringComparison.Ordinal);
    }

    [Fact]
    public void XdgFolder_AbsoluteValue_UsesIt() =>
        Assert.Equal(Chosen, AppPaths.XdgFolder(Chosen, Fallback));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/folder")]
    public void XdgFolder_UnsetOrRelativeValue_UsesTheFallback(string? value) =>
        Assert.Equal(Fallback, AppPaths.XdgFolder(value, Fallback));

    // Elsewhere, an existing user would start again with default settings.
    [Fact]
    public void Settings_AreWhereTheyHaveAlwaysBeen()
    {
        string folder = OperatingSystem.IsWindows()
            ? Environment.GetEnvironmentVariable("LOCALAPPDATA")!
            : Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") ?? Environment.GetEnvironmentVariable("HOME") + "/.config";

        Assert.Equal(Path.Combine(folder, "ControllerMagic"), AppPaths.Settings());
    }

    // A new Linux account has none of these folders yet.
    [Fact]
    public void Folders_AreAbsoluteEvenBeforeTheyExist()
    {
        Assert.True(Path.IsPathFullyQualified(AppPaths.Cache().Path));
        Assert.True(Path.IsPathFullyQualified(AppPaths.Settings()));
        Assert.True(Path.IsPathFullyQualified(AppPaths.LinuxConfig()));
    }

    [Fact]
    public void Cache_VariableWithSurroundingSpaces_IsTrimmed()
    {
        var result = Resolve($"  {Chosen}  ");

        Assert.Equal(Chosen, result.Path);
    }
}
