using System.Globalization;

namespace ControllerMagic;

internal interface IControllerPowerOff
{
    // Drops the pad's Bluetooth link, which switches a wireless pad off. False if nothing was disconnected.
    bool TryPowerOff(ulong bluetoothAddress);
}

// What counts as using the pad, in the units the poller already works in.
internal readonly record struct IdleThresholds(int StickDeadZone, int ScrollDeadZone);

// Switches a wireless pad off after it goes unused, as Steam would if it could see it: with HidHide
// hiding the pad, Steam's own "turn off when idle" never fires.
internal sealed class IdlePowerOff(TimeProvider clock, IControllerPowerOff power)
{
    // Past this a trigger is being pressed, not resting.
    private const byte TriggerThreshold = 30;

    private long? _lastActive;
    private bool _poweredOff;

    // Called every tick with a connected pad; powers it off once when it has been idle for the timeout.
    public void Observe(PadState pad, ulong? bluetoothAddress, IdleThresholds thresholds, TimeSpan timeout)
    {
        long now = clock.GetTimestamp();
        if (_lastActive is null || IsActive(pad, thresholds))
        {
            _lastActive = now;
            _poweredOff = false;
            return;
        }

        if (timeout <= TimeSpan.Zero || _poweredOff || bluetoothAddress is not { } address
            || clock.GetElapsedTime(_lastActive.Value, now) < timeout)
            return;

        _poweredOff = true;
        if (power.TryPowerOff(address))
            AppLog.Default.Info($"IdlePowerOff: switched the controller off after {timeout.TotalMinutes:0} min unused");
    }

    // The next observation starts a fresh wait: a new pad, or one a fullscreen game was using.
    public void Reset()
    {
        _lastActive = null;
        _poweredOff = false;
    }

    internal static bool IsActive(PadState pad, IdleThresholds thresholds) =>
        pad.AnyTouchActive
        || (pad.Buttons & PadButtons.TouchpadClick) != 0
        || IsActiveBesidesTouchpad(pad, thresholds);

    internal static bool IsActiveBesidesTouchpad(PadState pad, IdleThresholds thresholds) =>
        (pad.Buttons & ~PadButtons.TouchpadClick) != PadButtons.None
        || pad.LeftTrigger > TriggerThreshold
        || pad.RightTrigger > TriggerThreshold
        || !StickMath.IsInsideDeadZone(StickMath.Magnitude(pad.LeftThumbX, pad.LeftThumbY), thresholds.StickDeadZone)
        || !StickMath.IsInsideDeadZone(StickMath.Magnitude(pad.RightThumbX, pad.RightThumbY), thresholds.ScrollDeadZone);

    // SDL reports a PlayStation pad's Bluetooth address as its serial, with or without separators.
    internal static ulong? ParseBluetoothAddress(string? serial)
    {
        if (string.IsNullOrEmpty(serial))
            return null;

        string hex = serial.Replace(":", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        return hex.Length == 12
            && ulong.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong address)
            && address != 0
                ? address
                : null;
    }
}
