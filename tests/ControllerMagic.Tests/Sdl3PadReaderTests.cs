using ControllerMagic;
using SDL;
using Xunit;

namespace ControllerMagic.Tests;

public class Sdl3PadReaderTests
{
    [Fact]
    public void ReportStampIsFree_OnlyForPlayStationPads_SinceSwitchPadsPowerTheirImuForIt()
    {
        var free = Enum.GetValues<SDL_GamepadType>().Where(Sdl3PadReader.ReportStampIsFree);

        Assert.Equal(
            [SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4, SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5],
            free.Order());
    }

    [Fact]
    public void FaceButtonsFor_NintendoLabels_FollowThePrintedLabelsNotThePositions() =>
        Assert.Equal(
            new Sdl3PadReader.FaceButtonMap(PadButtons.B, PadButtons.A, PadButtons.Y, PadButtons.X),
            Sdl3PadReader.FaceButtonsFor(SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_B));

    [Theory]
    [InlineData(SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_A)]
    [InlineData(SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_CROSS)]
    [InlineData(SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_UNKNOWN)]
    public void FaceButtonsFor_XboxAndPlayStationLabels_KeepsThePositions(SDL_GamepadButtonLabel southLabel) =>
        Assert.Equal(Sdl3PadReader.FaceButtonMap.Xbox, Sdl3PadReader.FaceButtonsFor(southLabel));

    // BatteryLevel is internal, so the expectation is passed by name.
    [Theory]
    [InlineData(0, "Empty")]
    [InlineData(5, "Empty")]
    [InlineData(6, "Low")]
    [InlineData(20, "Low")]
    [InlineData(21, "Medium")]
    [InlineData(70, "Medium")]
    [InlineData(71, "Full")]
    [InlineData(100, "Full")]
    [InlineData(-1, "Unknown")]
    public void ToBatteryLevel_OnBattery_UsesSdl2sCoarseCutOffs(int percent, string expected) =>
        Assert.Equal(
            Enum.Parse<BatteryLevel>(expected),
            Sdl3PadReader.ToBatteryLevel(SDL_PowerState.SDL_POWERSTATE_ON_BATTERY, percent));

    [Theory]
    [InlineData(SDL_PowerState.SDL_POWERSTATE_CHARGING)]
    [InlineData(SDL_PowerState.SDL_POWERSTATE_CHARGED)]
    [InlineData(SDL_PowerState.SDL_POWERSTATE_NO_BATTERY)]
    public void ToBatteryLevel_OnCableOrCharging_IsWiredEvenWhenTheChargeIsLow(SDL_PowerState state) =>
        Assert.Equal(BatteryLevel.Wired, Sdl3PadReader.ToBatteryLevel(state, 3));

    [Theory]
    [InlineData(SDL_PowerState.SDL_POWERSTATE_UNKNOWN)]
    [InlineData(SDL_PowerState.SDL_POWERSTATE_ERROR)]
    public void ToBatteryLevel_UnknownOrError_IsUnknown(SDL_PowerState state) =>
        Assert.Equal(BatteryLevel.Unknown, Sdl3PadReader.ToBatteryLevel(state, 50));
}
