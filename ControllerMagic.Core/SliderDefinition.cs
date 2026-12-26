namespace ControllerMagic;

// One slider of the Settings window: what it is called, which setting it changes and how its value
// reads. Curve and Gauge, where there is one, draw what the value means next to it.
internal sealed record SliderDefinition(
    SettingsPage Page, string Name, SettingRange Range,
    Func<AppSettings, int> Get, Action<AppSettings, int> Set, Func<int, string> FormatReadout)
{
    // The response, 0..1, to an input of 0..1 at a slider value.
    public Func<int, double, double>? Curve { get; init; }

    // How full the dial is, 0..1, at a slider value.
    public Func<int, double>? Gauge { get; init; }

    // For the Windows and the Linux window alike.
    public static IEnumerable<SliderDefinition> On(SettingsPage page) => All.Where(slider => slider.Page == page);

    // In the order they are shown.
    private static readonly SliderDefinition[] All =
    [
        new(SettingsPage.Mouse, "Deadzone", AppSettings.StickDeadZoneRange,
            s => s.StickDeadZone, (s, v) => s.StickDeadZone = v,
            v => $"{v} / 32767")
        {
            Gauge = v => v / (double)AppSettings.StickDeadZoneRange.Max,
        },
        new(SettingsPage.Mouse, "Sensitivity", AppSettings.StickSensitivityRange,
            s => AppSettings.StickSensitivityRange.ToSlider(s.StickSensitivity),
            (s, v) => s.StickSensitivity = AppSettings.StickSensitivityRange.FromSlider(v),
            v => (v / 1000f).ToString("0.000")),
        new(SettingsPage.Mouse, "Acceleration curve", AppSettings.StickAccelPowerRange,
            s => AppSettings.StickAccelPowerRange.ToSlider(s.StickAccelPower),
            (s, v) => s.StickAccelPower = AppSettings.StickAccelPowerRange.FromSlider(v),
            v => (v / 10f).ToString("0.0"))
        {
            Curve = (v, t) => Math.Pow(t, v / 10.0),
        },
        new(SettingsPage.Mouse, "Speed ramp-up", AppSettings.StickRampSecondsRange,
            s => AppSettings.StickRampSecondsRange.ToSlider(s.StickRampSeconds),
            (s, v) => s.StickRampSeconds = AppSettings.StickRampSecondsRange.FromSlider(v),
            v => (v / 100f).ToString("0.00") + "s")
        {
            Curve = (v, t) =>
            {
                double seconds = v / 100.0;
                return ControllerPoller.ComputeHoldRamp(t * seconds, seconds);
            },
        },
        new(SettingsPage.Mouse, "Touchpad speed", AppSettings.TouchpadSpeedRange,
            s => s.TouchpadSpeed, (s, v) => s.TouchpadSpeed = v,
            v => $"{v} px")
        {
            Gauge = v => (v - AppSettings.TouchpadSpeedRange.Min) /
                (double)(AppSettings.TouchpadSpeedRange.Max - AppSettings.TouchpadSpeedRange.Min),
        },
        new(SettingsPage.Deadzones, "Scroll", AppSettings.ScrollDeadZoneRange,
            s => s.ScrollDeadZone, (s, v) => s.ScrollDeadZone = v,
            v => v.ToString()),
        new(SettingsPage.Deadzones, "Keyboard", AppSettings.KeyboardDeadZoneRange,
            s => s.KeyboardDeadZone, (s, v) => s.KeyboardDeadZone = v,
            v => v.ToString()),
        new(SettingsPage.Controller, "Turn off when idle", AppSettings.ControllerIdleOffMinutesRange,
            s => s.ControllerIdleOffMinutes, (s, v) => s.ControllerIdleOffMinutes = v,
            v => v == 0 ? "Never" : $"{v} min"),
    ];
}
