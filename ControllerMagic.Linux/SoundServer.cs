using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ControllerMagic;

// Volumes has one value per channel, where SoundServer.FullVolume is 100%.
internal sealed record Sink(string Name, string Description, bool IsConnected, bool IsMuted, IReadOnlyList<int> Volumes);

// The desktop's sound server, PipeWire or PulseAudio, through pactl.
internal sealed partial class SoundServer(Func<IReadOnlyList<string>, string> pactl)
{
    public const int FullVolume = 65536;

    // The full path, because .NET looks for a bare name in the app's and the current folder first.
    private const string PactlPath = "/usr/bin/pactl";

    // What the sound server lists when there is no real output.
    private const string PlaceholderSink = "auto_null";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // "Sink #52", on a line of its own.
    [GeneratedRegex(@"^Sink #\d+\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex SinkHeader { get; }

    // "front-left: 36700 /  56% / -15.10 dB", once per channel.
    [GeneratedRegex(@": +(\d+) +/", RegexOptions.CultureInvariant)]
    private static partial Regex ChannelVolume { get; }

    public SoundServer()
        : this(RunPactl)
    {
    }

    // Read from the text for people, because pactl's JSON replaces a name with an accent by "(null)".
    public IReadOnlyList<Sink> Sinks() =>
        [.. SinkHeader.Split(pactl(["list", "sinks"])).Skip(1).Select(Parse).Where(sink => sink.Name != PlaceholderSink)];

    public string DefaultSinkName() => pactl(["get-default-sink"]).Trim();

    public void SetDefaultSink(string name) => pactl(["set-default-sink", name]);

    public void SetVolumes(string sink, IEnumerable<int> volumes) =>
        pactl(["set-sink-volume", sink, .. volumes.Select(volume => volume.ToString())]);

    public void SetMuted(string sink, bool muted) => pactl(["set-sink-mute", sink, muted ? "1" : "0"]);

    private static Sink Parse(string sink)
    {
        string[] lines = sink.Split('\n');
        return new Sink(
            Field(lines, "Name"),
            Field(lines, "Description"),
            IsConnected(lines),
            Field(lines, "Mute") == "yes",
            [.. ChannelVolume.Matches(Field(lines, "Volume")).Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))]);
    }

    // A graphics card has an output for each of its sockets, with or without a screen plugged in.
    private static bool IsConnected(string[] lines)
    {
        string? active = FindField(lines, "Active Port");
        return active is null || !lines.Any(line =>
            line.StartsWith($"\t\t{active}: ", StringComparison.Ordinal) && line.EndsWith("not available)", StringComparison.Ordinal));
    }

    private static string Field(string[] lines, string name) =>
        FindField(lines, name) ?? throw new InvalidOperationException($"pactl listed a sound output without its {name}");

    // One tab in front; what belongs to a field below it has two.
    private static string? FindField(string[] lines, string name)
    {
        string start = $"\t{name}: ";
        return lines.FirstOrDefault(line => line.StartsWith(start, StringComparison.Ordinal))?[start.Length..];
    }

    private static string RunPactl(IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(PactlPath, arguments) { RedirectStandardOutput = true, RedirectStandardError = true };
        // In the user's language the fields have other names.
        start.Environment["LC_ALL"] = "C.UTF-8";

        ProcessTextOutput result;
        try
        {
            result = Process.RunAndCaptureText(start, Timeout);
        }
        catch (TimeoutException ex)
        {
            throw new InvalidOperationException($"pactl {arguments[0]} didn't answer in time", ex);
        }

        if (result.ExitStatus.ExitCode != 0)
            throw new InvalidOperationException($"pactl {string.Join(' ', arguments)} failed: {result.StandardError.Trim()}");

        return result.StandardOutput;
    }
}
