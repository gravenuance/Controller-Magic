using System.ComponentModel;
using System.Diagnostics;

namespace ControllerMagic;

// Runs a program that comes with the system and returns what it prints.
internal static class SystemCommand
{
    // A failure or a missing answer is an InvalidOperationException. Give the full path, because .NET
    // looks for a bare name in the app's and the current folder first.
    public static string Run(string path, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        var start = new ProcessStartInfo(path, arguments) { RedirectStandardOutput = true, RedirectStandardError = true };
        // In the user's language the output has other words.
        start.Environment["LC_ALL"] = "C.UTF-8";

        string command = $"{Path.GetFileName(path)} {string.Join(' ', arguments)}";
        ProcessTextOutput result;
        try
        {
            result = Process.RunAndCaptureText(start, timeout);
        }
        catch (TimeoutException ex)
        {
            throw new InvalidOperationException($"{command} didn't answer in time", ex);
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"{command} couldn't be started", ex);
        }

        if (result.ExitStatus.ExitCode != 0)
            throw new InvalidOperationException($"{command} failed: {result.StandardError.Trim()}");

        return result.StandardOutput;
    }
}
