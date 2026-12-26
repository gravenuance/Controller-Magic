namespace ControllerMagic;

// Starts the app at login through an entry in the user's autostart folder, which every Linux desktop
// reads. The entry decides: a user who removes or switches it off in the desktop's own startup
// settings isn't overruled at the next start.
internal sealed class Autostart(string configFolder, string executable, AppLog log)
{
    private const string CommandKey = "Exec=";

    // How desktops write "switched off" into an entry they keep.
    private static readonly string[] OffLines = ["Hidden=true", "X-GNOME-Autostart-enabled=false"];

    private readonly string _entryPath = Path.Combine(configFolder, "autostart", "controller-magic.desktop");

    public bool IsOn
    {
        get
        {
            try
            {
                return File.Exists(_entryPath) && !File.ReadLines(_entryPath).Any(OffLines.Contains);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Warning($"Autostart: couldn't read {_entryPath}", ex);
                return false;
            }
        }
    }

    // For the Settings window, which then shows IsOn: a change that failed is logged and not saved.
    public void TrySet(bool on, AppSettings settings)
    {
        try
        {
            if (on)
                Write(NewEntry());
            else if (File.Exists(_entryPath))
                File.Delete(_entryPath);
            // The user has chosen, so the first start's default no longer applies.
            settings.HasInitializedStartup = true;
            settings.RunAtStartup = on;
            settings.RequestSave();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning($"Autostart: couldn't change {_entryPath}", ex);
        }
    }

    // On from the first start ever, as on Windows; later starts only bring the entry up to date.
    public void Initialize(AppSettings settings)
    {
        try
        {
            if (settings.HasInitializedStartup)
                Refresh(settings);
            else
                TurnOnFirstTime(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warning($"Autostart: couldn't set up starting at login through {_entryPath}", ex);
        }
    }

    private void TurnOnFirstTime(AppSettings settings)
    {
        Write(NewEntry());
        settings.HasInitializedStartup = true;
        settings.RunAtStartup = true;
        settings.Save();
    }

    private void Refresh(AppSettings settings)
    {
        if (File.Exists(_entryPath))
            PointAtThisCopy();

        bool on = IsOn;
        if (settings.RunAtStartup == on)
            return;

        log.Info($"Autostart: starting at login is {(on ? "on" : "off")}, as in {_entryPath}");
        settings.RunAtStartup = on;
        settings.Save();
    }

    // Only the command, so what the desktop or the user added to the entry stays.
    private void PointAtThisCopy()
    {
        string[] lines = File.ReadAllLines(_entryPath);
        int command = Array.FindIndex(lines, line => line.StartsWith(CommandKey, StringComparison.Ordinal));
        if (command >= 0 && lines[command] == CommandLine)
            return;

        // The short way to switch an entry off has no command to update.
        if (command < 0 && lines.Contains("Hidden=true"))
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
