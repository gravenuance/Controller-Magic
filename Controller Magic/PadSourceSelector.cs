namespace ControllerMagic;

// Picks which reader's pad drives the app when both have one. The current pad keeps the input until
// the other shows input while it shows none, so an idle extra pad (a second, untouched XInput
// device) never takes over from the pad in the user's hands.
internal sealed class PadSourceSelector
{
    private PadSource _current = PadSource.None;

    public PadSource Choose(bool xinputConnected, bool xinputActive, bool sdlConnected, bool sdlActive)
    {
        _current = (xinputConnected, sdlConnected) switch
        {
            (false, false) => PadSource.None,
            (true, false) => PadSource.XInput,
            (false, true) => PadSource.Sdl,
            // With both present and neither held, SDL wins the tie: it's the reader with the pad's own identity.
            (true, true) => _current switch
            {
                PadSource.XInput => sdlActive && !xinputActive ? PadSource.Sdl : PadSource.XInput,
                PadSource.Sdl => xinputActive && !sdlActive ? PadSource.XInput : PadSource.Sdl,
                PadSource.None => xinputActive && !sdlActive ? PadSource.XInput : PadSource.Sdl,
                _ => throw new InvalidOperationException($"Unknown pad source {_current}"),
            },
        };
        return _current;
    }
}
