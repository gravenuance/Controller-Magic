using System.Net.NetworkInformation;

namespace ControllerMagic;

internal readonly record struct DriverStatus(bool HidHideInstalled, bool NetworkAvailable);

internal static class DriverDependency
{
    // Isolated from the I/O checks that produce DriverStatus so it's a plain, directly testable
    // function - the toggle is usable offline once HidHide is already installed, or while it
    // isn't yet as long as a first-time install could be attempted.
    internal static bool ShouldToggleBeEnabled(DriverStatus status) =>
        status.HidHideInstalled || status.NetworkAvailable;

    public static DriverStatus Detect(IHidHide hidHide) => new(
        HidHideInstalled: hidHide.IsInstalled,
        NetworkAvailable: IsNetworkAvailable());

    private static bool IsNetworkAvailable()
    {
        try
        {
            return NetworkInterface.GetIsNetworkAvailable();
        }
        catch (Exception ex)
        {
            AppLog.Default.Warning("DriverDependency: failed to query network availability", ex);
            return false;
        }
    }
}
