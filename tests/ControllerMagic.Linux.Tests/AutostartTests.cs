using Xunit;

namespace ControllerMagic.Tests;

public sealed class AutostartTests : IDisposable
{
    private const string Executable = "/opt/controller-magic/controller-magic";
    private const string Command = "Exec=\"/opt/controller-magic/controller-magic\"";

    private readonly string _dir = Directory.CreateTempSubdirectory("cm-autostart-").FullName;
    private readonly AppLog _log;
    private readonly SettingsStore _store;

    public AutostartTests()
    {
        _log = new AppLog(Path.Combine(_dir, "app.log"), TimeProvider.System);
        _store = new SettingsStore(Path.Combine(_dir, "settings.json"), legacyPath: null, TimeProvider.System, _log);
    }

    public void Dispose()
    {
        _store.Dispose();
        _log.Flush();
        Directory.Delete(_dir, recursive: true);
    }

    private string EntryPath => Path.Combine(_dir, "autostart", "controller-magic.desktop");

    private AppSettings Initialize(string executable = Executable)
    {
        var settings = _store.Load();
        new Autostart(_dir, executable, _log).Initialize(settings);
        return settings;
    }

    [Fact]
    public void FirstStart_TurnsItOnAndRemembers()
    {
        Initialize();

        Assert.Equal(
            "[Desktop Entry]\nType=Application\nName=Controller Magic\n"
            + "Comment=Turn a controller into a mouse, keyboard, and media remote\n"
            + Command + "\nTerminal=false\n",
            File.ReadAllText(EntryPath));
        var saved = _store.Load();
        Assert.True(saved.HasInitializedStartup);
        Assert.True(saved.RunAtStartup);
    }

    [Fact]
    public void EntryRemovedByTheUser_StaysAway()
    {
        Initialize();
        File.Delete(EntryPath);

        Initialize();

        Assert.False(File.Exists(EntryPath));
        Assert.False(_store.Load().RunAtStartup);
    }

    [Fact]
    public void AppMoved_ChangesOnlyTheCommand()
    {
        Initialize("/home/someone/Downloads/controller-magic");
        File.AppendAllText(EntryPath, "X-GNOME-Autostart-enabled=false\n");

        Initialize();

        string[] lines = File.ReadAllLines(EntryPath);
        Assert.Contains(Command, lines);
        Assert.Contains("X-GNOME-Autostart-enabled=false", lines);
        Assert.Single(lines, line => line.StartsWith("Exec=", StringComparison.Ordinal));
    }

    [Fact]
    public void EntryWithoutACommand_IsWrittenAgain()
    {
        Initialize();
        File.WriteAllText(EntryPath, "");

        Initialize();

        Assert.Contains(Command, File.ReadAllLines(EntryPath));
    }

    [Theory]
    [InlineData("Hidden=true")]
    [InlineData("X-GNOME-Autostart-enabled=false")]
    public void EntrySwitchedOffByTheDesktop_IsShownAsOff(string line)
    {
        Initialize();
        File.AppendAllText(EntryPath, line + "\n");

        Assert.False(Initialize().RunAtStartup);
    }

    // The short form the autostart specification gives for switching an entry off.
    [Fact]
    public void EntryHiddenByTheUser_IsLeftAlone()
    {
        const string hidden = "[Desktop Entry]\nHidden=true\n";
        Initialize();
        File.WriteAllText(EntryPath, hidden);

        Initialize();

        Assert.Equal(hidden, File.ReadAllText(EntryPath));
    }

    [Fact]
    public void FolderCantBeMade_TriesAgainNextTime()
    {
        File.WriteAllText(Path.Combine(_dir, "autostart"), "a file where the folder belongs");
        Assert.False(Initialize().HasInitializedStartup);

        File.Delete(Path.Combine(_dir, "autostart"));
        Initialize();

        Assert.True(File.Exists(EntryPath));
    }

    // Expected values follow the Desktop Entry specification: quoting first, then the file's own escapes.
    [Theory]
    [InlineData("/opt/My Apps/cm", "\"/opt/My Apps/cm\"")]
    [InlineData("/opt/100%/cm", "\"/opt/100%%/cm\"")]
    [InlineData("/opt/a$b/cm", """
        "/opt/a\\$b/cm"
        """)]
    [InlineData("""/opt/a\b/cm""", """
        "/opt/a\\\\b/cm"
        """)]
    public void Quote_EscapesWhatTheDesktopWouldInterpret(string path, string expected) =>
        Assert.Equal(expected, Autostart.Quote(path));
}
