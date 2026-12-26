namespace ControllerMagic;

// A folder plus the reason an environment override was ignored, so the caller can log it.
internal readonly record struct ResolvedDirectory(string Path, string? Warning = null);

// Where the app keeps its files: %LocalAppData%\ControllerMagic for all of them on Windows, and on
// Linux the user's cache and config folders.
internal static class AppPaths
{
    internal const string CacheDirVariable = "CONTROLLERMAGIC_CACHE_DIR";
    private const string AppFolderName = "ControllerMagic";

    // What the app can rebuild: the log and downloaded drivers.
    internal static ResolvedDirectory Cache() => Cache(
        Environment.GetEnvironmentVariable,
        OperatingSystem.IsWindows() ? LocalAppData : XdgHome("XDG_CACHE_HOME", ".cache"));

    // A blank variable counts as unset; a relative one would resolve against whatever the working
    // directory happens to be, so it is rejected with a warning for the caller to log.
    internal static ResolvedDirectory Cache(Func<string, string?> getEnvironmentVariable, string userCache)
    {
        string fallback = Path.Combine(userCache, AppFolderName);
        string? value = getEnvironmentVariable(CacheDirVariable)?.Trim();
        if (string.IsNullOrEmpty(value))
            return new ResolvedDirectory(fallback);

        if (!Path.IsPathFullyQualified(value))
            return new ResolvedDirectory(fallback, $"{CacheDirVariable} is not an absolute path ({value}); using {fallback}.");

        return new ResolvedDirectory(value);
    }

    internal static string Settings() =>
        Path.Combine(OperatingSystem.IsWindows() ? LocalAppData : LinuxConfig(), AppFolderName);

    // Where Linux programs, the desktop among them, keep a user's configuration.
    internal static string LinuxConfig() => XdgHome("XDG_CONFIG_HOME", ".config");

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    // Not GetFolderPath for the folder itself: it returns "" while the folder doesn't exist yet.
    private static string XdgHome(string variable, string underHome) => XdgFolder(
        Environment.GetEnvironmentVariable(variable),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify), underHome));

    // The XDG specification has a relative value ignored.
    internal static string XdgFolder(string? value, string fallback) =>
        value is not null && Path.IsPathFullyQualified(value) ? value : fallback;
}
