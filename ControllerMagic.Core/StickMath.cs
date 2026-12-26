namespace ControllerMagic;

internal static class StickMath
{
    // A centred stick is at rest even with the deadzone at 0; otherwise it scrolls or picks a sector.
    public static bool IsInsideDeadZone(double magnitude, int deadZone) => magnitude == 0 || magnitude < deadZone;

    // In double: a fully deflected corner (-32768, -32768) overflows int to a negative sum.
    public static double Magnitude(short x, short y) => Math.Sqrt(((double)x * x) + ((double)y * y));
}
