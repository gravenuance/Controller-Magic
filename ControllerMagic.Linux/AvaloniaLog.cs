using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Logging;

namespace ControllerMagic;

// Puts what Avalonia reports as an error in the app's log; it keeps quiet about it otherwise, also when
// the tray icon can't be shown.
internal sealed partial class AvaloniaLog(AppLog log) : ILogSink
{
    public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Error;

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
        Log(level, area, source, messageTemplate, []);

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        if (!IsEnabled(level, area))
            return;

        // The template names its values, in order: "Unable to register.\n{Exception}".
        int next = 0;
        string message = Placeholder().Replace(messageTemplate, name =>
            next < propertyValues.Length ? Convert.ToString(propertyValues[next++], CultureInfo.InvariantCulture) ?? "" : name.Value);
        log.Warning($"Avalonia ({area}): {message}");
    }

    [GeneratedRegex(@"\{[^{}]+\}")]
    private static partial Regex Placeholder();
}
