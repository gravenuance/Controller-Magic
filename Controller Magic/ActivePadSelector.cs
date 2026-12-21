namespace ControllerMagic;

// HasOwnPath is false when SDL gives no real device path: an XInput pad's slot placeholder, or none.
internal readonly record struct PadReading(uint Id, PadButtons Buttons, bool HasOwnPath);

// Picks which open pad drives the app. Only a new button press counts as the user picking a pad up:
// stick drift, a resting touch or a sagging trigger read as input for ever, so they can neither take
// control nor keep it. Another pad takes over when it presses a button while the current pad holds
// none and pressed none within MirrorWindow, so an untouched extra pad never takes over from the pad
// in the user's hands.
internal sealed class ActivePadSelector(TimeProvider clock)
{
    // DS4Windows or Steam Input can mirror one pad as a second one, so one press reaches both a tick
    // or two apart; a press that close to one on the current pad is that echo, not a new pad.
    private static readonly TimeSpan MirrorWindow = TimeSpan.FromMilliseconds(250);

    private readonly List<Presses> _pads = [];
    private Presses? _current;

    private sealed class Presses(uint id, bool hasOwnPath)
    {
        public uint Id { get; } = id;
        public bool HasOwnPath { get; } = hasOwnPath;
        public bool Present { get; set; }
        public bool Held { get; private set; }
        public bool PressedNow { get; private set; }
        public long? LastPressAt { get; private set; }

        public void Observe(PadButtons buttons, long now)
        {
            Present = true;
            bool held = buttons != PadButtons.None;
            PressedNow = held && !Held;
            Held = held;
            if (PressedNow)
                LastPressAt = now;
        }
    }

    // Takes every connected pad, each tick; null when there is none.
    public uint? Choose(IReadOnlyList<PadReading> readings)
    {
        Observe(readings);

        if (_current is not { Present: true })
            _current = Preferred(pressedNow: true) ?? Preferred(pressedNow: false);
        else if (!IsInUse(_current))
            _current = Preferred(pressedNow: true) ?? _current;

        return _current?.Id;
    }

    private void Observe(IReadOnlyList<PadReading> readings)
    {
        foreach (var pad in _pads)
            pad.Present = false;

        long now = clock.GetTimestamp();
        for (int i = 0; i < readings.Count; i++)
        {
            var reading = readings[i];
            PressesOf(reading).Observe(reading.Buttons, now);
        }

        _pads.RemoveAll(static pad => !pad.Present);
    }

    private Presses PressesOf(PadReading reading)
    {
        foreach (var pad in _pads)
        {
            if (pad.Id == reading.Id)
                return pad;
        }

        var added = new Presses(reading.Id, reading.HasOwnPath);
        _pads.Add(added);
        return added;
    }

    private bool IsInUse(Presses pad) =>
        pad.Held || (pad.LastPressAt is { } pressed && clock.GetElapsedTime(pressed) < MirrorWindow);

    // A pad with its own path wins a tie: it is the real one when an XInput pad mirrors it.
    private Presses? Preferred(bool pressedNow)
    {
        Presses? best = null;
        foreach (var pad in _pads)
        {
            if (pressedNow && !pad.PressedNow)
                continue;
            if (pad.HasOwnPath)
                return pad;
            best ??= pad;
        }

        return best;
    }
}
