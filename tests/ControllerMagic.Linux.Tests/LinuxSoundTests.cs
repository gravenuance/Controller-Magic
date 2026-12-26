using Xunit;

namespace ControllerMagic.Tests;

public class LinuxSoundTests
{
    private const string Speakers = "alsa_output.pci-0000_00_1f.3.analog-stereo";
    private const string Television = "alsa_output.pci-0000_01_00.1.hdmi-stereo";

    private readonly List<string> _changes = [];
    private string _sinks = "";
    private string _default = Speakers;

    private SoundServer Server => new(Answer);

    // The part of pactl the app uses, with answers as pactl 17 gives them.
    private string Answer(IReadOnlyList<string> arguments)
    {
        switch (string.Join(' ', arguments))
        {
            case "list sinks":
                return _sinks;
            case "get-default-sink":
                return _default + "\n";
            default:
                _changes.Add(string.Join(' ', arguments));
                return "";
        }
    }

    private static string SinkText(string name, string description, int left, int right, string mute = "no", string ports = "") =>
        $"Sink #52\n\tState: SUSPENDED\n\tName: {name}\n\tDescription: {description}\n\tDriver: PipeWire\n\tMute: {mute}\n"
        + $"\tVolume: front-left: {left} /  50% / -18.06 dB,   front-right: {right} /  50% / -18.06 dB\n\t        balance 0.00\n"
        + "\tBase Volume: 65536 / 100% / 0.00 dB\n\tProperties:\n\t\tdevice.description = \"Other\"\n"
        + ports + "\tFormats:\n\t\tpcm\n";

    private static string Ports(string availability) =>
        "\tPorts:\n\t\thdmi-output-1: HDMI 2 (type: HDMI, priority: 5800, not available)\n"
        + $"\t\thdmi-output-0: HDMI (type: HDMI, priority: 5900, availability group: Legacy 1, {availability})\n"
        + "\tActive Port: hdmi-output-0\n";

    private VolumeLevel? Step(VolumeStep step)
    {
        VolumeLevel? level = null;
        new VolumeStepper(new LinuxVolume(Server)).Step(step, l => level = l);
        return level;
    }

    [Fact]
    public void Active_ListsTheOutputsWithTheNamesTheDesktopShows()
    {
        _sinks = SinkText(Speakers, "Built-in Audio Analog Stereo", 32768, 32768) + "\n" + SinkText(Television, "TV é", 65536, 65536);

        Assert.Equal(
            [new SoundOutput(Speakers, "Built-in Audio Analog Stereo"), new SoundOutput(Television, "TV é")],
            new LinuxSoundOutputs(Server).Active());
    }

    [Theory]
    [InlineData("available", 1)]
    [InlineData("availability unknown", 1)]
    [InlineData("not available", 0)]
    public void Active_LeavesOutASocketWithNothingPluggedIn(string availability, int expected)
    {
        _sinks = SinkText(Television, "TV", 65536, 65536, ports: Ports(availability));

        Assert.Equal(expected, new LinuxSoundOutputs(Server).Active().Count);
    }

    [Fact]
    public void Active_OnlyThePlaceholder_IsEmpty()
    {
        _sinks = SinkText("auto_null", "Dummy Output", 65536, 65536);

        Assert.Empty(new LinuxSoundOutputs(Server).Active());
    }

    [Fact]
    public void Cycle_MakesTheNextOutputTheDefault()
    {
        _sinks = SinkText(Speakers, "Built-in Audio", 32768, 32768) + "\n" + SinkText(Television, "TV", 65536, 65536);

        var chosen = new SoundOutputCycler(new LinuxSoundOutputs(Server)).Cycle(CycleDirection.Next);

        Assert.Equal(Television, chosen?.Id);
        Assert.Equal([$"set-default-sink {Television}"], _changes);
    }

    [Theory]
    [InlineData("Something else")]
    [InlineData("Sink #1\n\tName: desk\n")]
    public void UnknownAnswer_ReportsAFailureInsteadOfCrashing(string answer)
    {
        _sinks = answer;

        Assert.Null(new SoundOutputCycler(new LinuxSoundOutputs(Server)).Cycle(CycleDirection.Next));
        Assert.Null(Step(VolumeStep.Up));
        Assert.Empty(_changes);
    }

    [Fact]
    public void StepUp_AddsSixPercent()
    {
        _sinks = SinkText(Television, "TV", 65536, 65536) + "\n" + SinkText(Speakers, "Built-in Audio", 32768, 32768);

        Assert.Equal(new VolumeLevel(56, Muted: false), Step(VolumeStep.Up));
        Assert.Equal([$"set-sink-volume {Speakers} 36700 36700"], _changes);
    }

    [Fact]
    public void StepDown_KeepsTheBalance()
    {
        _sinks = SinkText(Speakers, "Built-in Audio", 32768, 16384);

        Assert.Equal(new VolumeLevel(44, Muted: false), Step(VolumeStep.Down));
        Assert.Equal([$"set-sink-volume {Speakers} 28836 14418"], _changes);
    }

    [Theory]
    [InlineData(true, 65000, 65536)]
    [InlineData(true, 78643, 78643)] // 120%, set in the desktop's settings
    [InlineData(true, 0, 3932)]
    [InlineData(false, 1000, 0)]
    [InlineData(false, 0, 0)]
    public void Step_StaysWithinTheRange(bool up, int before, int after)
    {
        _sinks = SinkText(Speakers, "Built-in Audio", before, before);

        Step(up ? VolumeStep.Up : VolumeStep.Down);

        Assert.Equal([$"set-sink-volume {Speakers} {after} {after}"], _changes);
    }

    [Fact]
    public void StepUp_AfterSteppingDownToSilence_BringsTheBalanceBack()
    {
        var volume = new LinuxVolume(Server);
        var stepper = new VolumeStepper(volume);
        _sinks = SinkText(Speakers, "Built-in Audio", 3000, 1500);
        stepper.Step(VolumeStep.Down, _ => { });
        _sinks = SinkText(Speakers, "Built-in Audio", 0, 0);

        stepper.Step(VolumeStep.Up, _ => { });

        Assert.Equal([$"set-sink-volume {Speakers} 0 0", $"set-sink-volume {Speakers} 3932 1966"], _changes);
    }

    // Regression: 42% steps down to 1, not to 0, and "1 0" was taken for the balance.
    [Fact]
    public void StepUp_TheLastStepsLeftTooLittleToShowTheBalance_BringsItBack()
    {
        var stepper = new VolumeStepper(new LinuxVolume(Server));
        _sinks = SinkText(Speakers, "Built-in Audio", 3933, 1966);
        stepper.Step(VolumeStep.Down, _ => { });
        _sinks = SinkText(Speakers, "Built-in Audio", 1, 0);
        stepper.Step(VolumeStep.Down, _ => { });
        _sinks = SinkText(Speakers, "Built-in Audio", 0, 0);

        stepper.Step(VolumeStep.Up, _ => { });

        Assert.Equal(
            [$"set-sink-volume {Speakers} 1 0", $"set-sink-volume {Speakers} 0 0", $"set-sink-volume {Speakers} 3932 1965"],
            _changes);
    }

    [Fact]
    public void StepUp_AnotherOutputWasSilenced_DoesNotTakeItsBalance()
    {
        var stepper = new VolumeStepper(new LinuxVolume(Server));
        _sinks = SinkText(Speakers, "Built-in Audio", 3000, 1500);
        stepper.Step(VolumeStep.Down, _ => { });
        _default = Television;
        _sinks = SinkText(Television, "TV", 0, 0);

        stepper.Step(VolumeStep.Up, _ => { });

        Assert.Equal($"set-sink-volume {Television} 3932 3932", _changes[^1]);
    }

    [Fact]
    public void StepUp_Muted_Unmutes()
    {
        _sinks = SinkText(Speakers, "Built-in Audio", 32768, 32768, mute: "yes");

        Assert.Equal(new VolumeLevel(56, Muted: false), Step(VolumeStep.Up));
        Assert.Equal([$"set-sink-mute {Speakers} 0", $"set-sink-volume {Speakers} 36700 36700"], _changes);
    }

    [Fact]
    public void StepDown_Muted_StaysMuted()
    {
        _sinks = SinkText(Speakers, "Built-in Audio", 32768, 32768, mute: "yes");

        Assert.Equal(new VolumeLevel(44, Muted: true), Step(VolumeStep.Down));
    }

    [Fact]
    public void Step_NoDefaultOutput_ReportsNone()
    {
        _default = "";
        _sinks = SinkText(Speakers, "Built-in Audio", 32768, 32768);

        Assert.Null(Step(VolumeStep.Up));
        Assert.Empty(_changes);
    }
}
