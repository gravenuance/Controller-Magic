namespace ControllerMagic;

// Picks which reader's pad drives the app when both have one. Only a new button press counts as the
// user picking a pad up: stick drift, a resting touch or a sagging trigger read as input for ever, so
// they can neither take control nor keep it. The other pad takes over when it presses a button while
// the current pad holds none and pressed none within MirrorWindow, so an untouched extra pad (a
// second XInput device) never takes over from the pad in the user's hands.
internal sealed class PadSourceSelector(TimeProvider clock)
{
    // DS4Windows or Steam Input can mirror one pad onto both readers, so one press reaches both a
    // tick or two apart; a press that close to one on the current pad is that echo, not a new pad.
    private static readonly TimeSpan MirrorWindow = TimeSpan.FromMilliseconds(250);

    private PadSource _current = PadSource.None;
    private Presses _xinput;
    private Presses _sdl;

    private struct Presses
    {
        public bool Held;
        public bool PressedNow;
        public long? LastPressAt;

        public void Observe(PadState? pad, long now)
        {
            bool held = pad is { } state && state.Buttons != PadButtons.None;
            PressedNow = held && !Held;
            Held = held;
            if (PressedNow)
                LastPressAt = now;
        }
    }

    public PadSource Choose(PadState? xinput, PadState? sdl)
    {
        long now = clock.GetTimestamp();
        _xinput.Observe(xinput, now);
        _sdl.Observe(sdl, now);

        _current = (xinput.HasValue, sdl.HasValue) switch
        {
            (false, false) => PadSource.None,
            (true, false) => PadSource.XInput,
            (false, true) => PadSource.Sdl,
            (true, true) => _current switch
            {
                PadSource.XInput => TakesOver(_sdl, _xinput) ? PadSource.Sdl : PadSource.XInput,
                PadSource.Sdl => TakesOver(_xinput, _sdl) ? PadSource.XInput : PadSource.Sdl,
                // With neither pressing, SDL wins the tie: it's the reader with the pad's own identity.
                PadSource.None => _xinput.PressedNow && !_sdl.PressedNow ? PadSource.XInput : PadSource.Sdl,
                _ => throw new InvalidOperationException($"Unknown pad source {_current}"),
            },
        };
        return _current;
    }

    private bool TakesOver(Presses other, Presses current) =>
        other.PressedNow
        && !current.Held
        && (current.LastPressAt is not { } pressed || clock.GetElapsedTime(pressed) >= MirrorWindow);
}
