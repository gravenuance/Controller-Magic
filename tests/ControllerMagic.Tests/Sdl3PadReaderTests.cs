using Microsoft.Extensions.Time.Testing;
using SDL;
using Xunit;
using static SDL.SDL3;

namespace ControllerMagic.Tests;

// Runs the real SDL with virtual pads only. SDL is process-wide, so every test that starts it
// belongs in this class, whose tests never run in parallel.
public sealed class Sdl3PadReaderTests : IDisposable
{
    // Serials follow the order the pads arrived in.
    private const int First = 1;
    private const int Second = 2;

    private static readonly Color Orange = Color.FromArgb(0x40, 0x18, 0x00);
    private static readonly Color Green = Color.FromArgb(0x00, 0x40, 0x10);

    private readonly FakeTimeProvider _clock = new();
    private readonly Sdl3PadReader _reader;
    private readonly VirtualPad _first;
    private readonly VirtualPad _second;

    public Sdl3PadReaderTests()
    {
        // Pads plugged into the machine running the tests stay out of them.
        SDL_SetHint(SDL_HINT_XINPUT_ENABLED, "0");
        SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI, "0");
        SDL_SetHint(SDL_HINT_JOYSTICK_DIRECTINPUT, "0");

        _reader = new Sdl3PadReader(_clock);
        _first = new VirtualPad();
        _second = new VirtualPad();
        Tick();
    }

    public void Dispose()
    {
        _second.Dispose();
        _first.Dispose();
        _reader.Dispose();
    }

    private PadState Tick()
    {
        _reader.PumpEvents();
        _reader.TryGetLatest(out var state);
        return state;
    }

    [Fact]
    public void TryGetLatest_PressOnThePadListedSecond_HandsItOut()
    {
        int? before = _reader.ActiveConnection?.Serial;

        _second.PressSouth();
        var state = Tick();

        Assert.Equal(First, before);
        Assert.Equal(Second, _reader.ActiveConnection?.Serial);
        Assert.Equal(PadButtons.A, state.Buttons);
    }

    [Fact]
    public void TryGetLatest_ThePadInUseIsUnplugged_TheOtherTakesOver()
    {
        _first.Unplug();
        Tick();

        Assert.Equal(Second, _reader.ActiveConnection?.Serial);
        Assert.Equal([Second], _reader.Connections.Select(pad => pad.Serial));
    }

    [Fact]
    public void TryGetLatest_APadIsSwitchedOffAndOnAgain_ItIsInUseWithoutAPress()
    {
        _first.Unplug();
        Tick();
        using var switchedOnAgain = new VirtualPad();
        Tick();

        Assert.Equal(Second + 1, _reader.ActiveConnection?.Serial);
    }

    [Fact]
    public void Connections_ListThePadsNotInUseToo() =>
        Assert.Equal([First, Second], _reader.Connections.Select(pad => pad.Serial));

    // SDL lights them on every DualSense it opens.
    [Fact]
    public void SetPlayerLights_TwoDualSenses_SwitchesThemOffOnBoth()
    {
        _reader.SetPlayerLights(ControllerLights.PlayerLightsOff);

        Assert.Equal([0], _first.PlayerLightMasks);
        Assert.Equal([0], _second.PlayerLightMasks);
    }

    // Regression: SDL's LED reset ~10 s after a pad opens lit them again, since nothing was re-sent.
    [Fact]
    public void SetPlayerLights_SameMaskThreeSecondsAfterOpening_IsSentAgain()
    {
        _reader.SetPlayerLights(ControllerLights.PlayerLightsOff);

        _clock.Advance(TimeSpan.FromSeconds(3));
        _reader.SetPlayerLights(ControllerLights.PlayerLightsOff);

        Assert.Equal([0, 0], _first.PlayerLightMasks);
    }

    [Fact]
    public void SetLightbar_EveryPadFollowsTheMode()
    {
        _reader.SetLightbar(Orange);
        _second.PressSouth();
        Tick();

        _reader.SetLightbar(Green);

        Assert.Equal([Orange, Green], _first.LightbarColors);
        Assert.Equal([Orange, Green], _second.LightbarColors);
    }

    // Regression: SDL drops a colour equal to its last one for 5 s, so a game's colour stayed on.
    [Fact]
    public void SetLightbar_SameColourSoonAfterARelease_ReachesThePadAgain()
    {
        _reader.SetLightbar(Orange);
        _reader.ReleaseLightbar();
        _first.LightbarColors.Clear();

        _reader.SetLightbar(Orange);

        Assert.Equal(Orange, _first.LightbarColors.LastOrDefault());
    }
}
