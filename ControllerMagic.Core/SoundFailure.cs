using System.Runtime.InteropServices;

namespace ControllerMagic;

internal static class SoundFailure
{
    // Windows: interop turns a failing HRESULT into one of these, not always a COMException.
    // Linux: InvalidOperationException, or ExternalException when pactl is missing.
    public static bool IsExpected(Exception exception) =>
        exception is ExternalException or UnauthorizedAccessException or InvalidCastException or ArgumentException or InvalidOperationException;
}
