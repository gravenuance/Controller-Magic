namespace ControllerMagic;

// HasOwnPath is false when SDL gives no real device path: an XInput pad's slot placeholder, or none.
internal readonly record struct PadReading(uint Id, PadButtons Buttons, bool HasOwnPath);

// Picks which open pad drives the app. Stick drift, a resting touch or a sagging trigger read as input
// for ever, so they neither take control nor keep it. A pad takes over by a new button press while the
// current pad holds none and pressed none within MirrorWindow, or by arriving while the current pad has
// pressed nothing since it got control.
internal sealed class ActivePadSelector(TimeProvider clock)
{
    // DS4Windows or Steam Input can mirror one pad as a second one, so one press reaches both a tick
    // or two apart; a press that close to one on the current pad is that echo, not a new pad.
    private static readonly TimeSpan MirrorWindow = TimeSpan.FromMilliseconds(250);

    private readonly List<Presses> _pads = [];
    private Presses? _current;

    // Whether the current pad has pressed a button since it got control; presses made during a
    // fullscreen game or a pause aren't seen here.
    private bool _currentWasPressed;

    private sealed class Presses(uint id, bool hasOwnPath)
    {
        public uint Id { get; } = id;
        public bool HasOwnPath { get; } = hasOwnPath;
        public bool Present { get; set; }
        public bool ArrivedNow { get; set; } = true;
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

        var previous = _current;
        if (previous is not { Present: true })
            _current = Preferred(static pad => pad.PressedNow) ?? Preferred(static _ => true);
        else if (!IsInUse(previous))
            _current = Preferred(static pad => pad.PressedNow) ?? ArrivalOver(previous) ?? previous;

        if (_current != previous)
            _currentWasPressed = false;
        _currentWasPressed |= _current is { PressedNow: true };

        return _current?.Id;
    }

    // An arrival without its own path may only mirror a current pad that has one.
    private Presses? ArrivalOver(Presses current) =>
        !_currentWasPressed && Preferred(static pad => pad.ArrivedNow) is { } arrived
            && (arrived.HasOwnPath || !current.HasOwnPath)
                ? arrived
                : null;

    private void Observe(IReadOnlyList<PadReading> readings)
    {
        foreach (var pad in _pads)
        {
            pad.Present = false;
            pad.ArrivedNow = false;
        }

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
    private Presses? Preferred(Func<Presses, bool> qualifies)
    {
        Presses? best = null;
        foreach (var pad in _pads)
        {
            if (!qualifies(pad))
                continue;
            if (pad.HasOwnPath)
                return pad;
            best ??= pad;
        }

        return best;
    }
}
