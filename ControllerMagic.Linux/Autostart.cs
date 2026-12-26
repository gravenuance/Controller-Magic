namespace ControllerMagic;

// Starts the app at login through an entry in the user's autostart folder, which every Linux desktop
// reads. The entry decides: a user who removes or switches it off in the desktop's own startup
// settings isn't overruled at the next start.
internal sealed class Autostart(string configFolder, string executable, AppLog log)
{
    private const string CommandKey = "Exec=";

    private readonly string _entryPath = Path.Combine(configFolder, "autostart", "controller-magic.desktop");

    // On from the first start ever, as on Windows; later starts only bring the entry up to date.
    public void Initialize(AppSettings settings)
    {
        try
        {
            bool changed = settings.HasInitializedStartup ? Refresh(settings) : TurnOnFirstTime(settings);
            if (changed)
                settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning($"Autostart: couldn't set up starting at login through {_entryPath}", ex);
        }
    }

    // True when the settings changed.
    private bool TurnOnFirstTime(AppSettings settings)
    {
        Write(NewEntry());
        settings.HasInitializedStartup = true;
        settings.RunAtStartup = true;
        return true;
    }

    private bool Refresh(AppSettings settings)
    {
        bool exists = File.Exists(_entryPath);
        if (exists)
            PointAtThisCopy();

        if (settings.RunAtStartup == exists)
            return false;

        log.Info($"Autostart: starting at login is {(exists ? "on" : "off")}, as {_entryPath} {(exists ? "exists" : "is gone")}");
        settings.RunAtStartup = exists;
        return true;
    }

    // Only the command, so what the desktop or the user added to the entry stays.
    private void PointAtThisCopy()
    {
        string[] lines = File.ReadAllLines(_entryPath);
        int command = Array.FindIndex(lines, line => line.StartsWith(CommandKey, StringComparison.Ordinal));
        if (command >= 0 && lines[command] == CommandLine)
            return;

        log.Info($"Autostart: {_entryPath} doesn't start this copy; pointing it at {executable}");
        if (command < 0)
        {
            Write(NewEntry());
            return;
        }

        lines[command] = CommandLine;
        Write(string.Join('\n', lines) + "\n");
    }

    private string NewEntry() =>
        $"""
        [Desktop Entry]
        Type=Application
        Name=Controller Magic
        Comment=Turn a controller into a mouse, keyboard, and media remote
        {CommandLine}
        Terminal=false

        """.ReplaceLineEndings("\n");

    private string CommandLine => CommandKey + Quote(executable);

    // The Desktop Entry specification escapes twice: once inside the quotes, and once for any value
    // in the file. A percent sign would start a placeholder.
    internal static string Quote(string path)
    {
        string quoted = path
            .Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("`", @"\`", StringComparison.Ordinal)
            .Replace("$", @"\$", StringComparison.Ordinal)
            .Replace("%", "%%", StringComparison.Ordinal);
        return $"\"{quoted.Replace(@"\", @"\\", StringComparison.Ordinal)}\"";
    }

    private void Write(string entry)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_entryPath)!);
        string temporary = _entryPath + ".tmp";
        File.WriteAllText(temporary, entry);
        File.Move(temporary, _entryPath, overwrite: true);
    }
}
