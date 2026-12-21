namespace ControllerMagic;

internal enum BlockResult
{
    AlreadyBlocked,
    NewlyBlocked,
    Failed,
}

// Drives the HidHide driver: cloaks the physical controller from every process except this app, so
// Xbox Game Bar and Steam never see a Guide-button press on it at all - there's no config flag
// either exposes to disable that, so this is the only reliable fix.
// The HidHide operations passthrough needs, so its state machine can run against a fake in tests.
internal interface IHidHide
{
    bool IsInstalled { get; }
    void EnsureAppAllowListed();
    BlockResult BlockDevice(string deviceInterfacePath);
    // False when HidHide didn't take the change.
    bool SetCloakingEnabled(bool enabled);
}

internal sealed class HidHideBridge : IHidHide
{
    public bool IsInstalled
    {
        get
        {
            try
            {
                return HidHideControlDevice.IsInstalled;
            }
            catch (Exception ex)
            {
                AppLog.Default.Warning("HidHideBridge: failed to query installation state", ex);
                return false;
            }
        }
    }

    public void EnsureAppAllowListed()
    {
        try
        {
            string exePath = System.Windows.Forms.Application.ExecutablePath;
            if (FinalPath.TryResolveDevicePath(exePath) is not { } imagePath)
            {
                AppLog.Default.Warning($"HidHideBridge: could not resolve the device path of {exePath}");
                return;
            }

            using var device = OpenDevice();
            var allowed = device.GetAllowList();
            var withApp = AddMissing(allowed, [imagePath]);
            if (withApp.Count == allowed.Count)
                return;

            device.SetAllowList(withApp);
            AppLog.Default.Info($"HidHideBridge: allow-listed {exePath}");
        }
        catch (Exception ex)
        {
            AppLog.Default.Warning("HidHideBridge: failed to allow-list this app", ex);
        }
    }

    // deviceInterfacePath is SDL's device *interface* path (SDL_GetGamepadPath's format); HidHide's
    // block-list keys on the device *instance* path instead, so it's converted here rather than
    // asking every caller to know about that distinction.
    public BlockResult BlockDevice(string deviceInterfacePath)
    {
        try
        {
            var instanceIds = ResolveInstanceIds(deviceInterfacePath);
            if (instanceIds.Count == 0)
            {
                AppLog.Default.Warning($"HidHideBridge: could not resolve an instance id for {deviceInterfacePath}");
                return BlockResult.Failed;
            }

            using var device = OpenDevice();
            var blocked = device.GetBlockList();
            var withDevice = AddMissing(blocked, instanceIds);
            if (withDevice.Count == blocked.Count)
                return BlockResult.AlreadyBlocked;

            device.SetBlockList(withDevice);
            return BlockResult.NewlyBlocked;
        }
        catch (Exception ex)
        {
            AppLog.Default.Warning($"HidHideBridge: failed to block {deviceInterfacePath}", ex);
            return BlockResult.Failed;
        }
    }

    private static HidHideControlDevice OpenDevice() =>
        HidHideControlDevice.TryOpen() ?? throw new InvalidOperationException("The HidHide driver isn't running.");

    // The lists are shared with other programs and written whole, so every existing entry stays.
    internal static IReadOnlyList<string> AddMissing(IReadOnlyList<string> existing, IReadOnlyList<string> wanted)
    {
        var known = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        return [.. existing, .. wanted.Where(known.Add)];
    }

    private static List<string> ResolveInstanceIds(string deviceInterfacePath)
    {
        if (PhysicalDeviceIdentity.IsXInputPlaceholderPath(deviceInterfacePath))
            return FindPhysicalXInputInstanceIds();

        return DeviceTree.InstanceIdOf(deviceInterfacePath) is { Length: > 0 } instanceId ? [instanceId] : [];
    }

    // XInput can't map a slot to a device, so every physical XInput pad is hidden. IsVirtual keeps
    // virtual pads that other tools create (DS4Windows and similar, through ViGEmBus) visible:
    // block-list entries persist and would hide them whenever HidHide cloaking is on, even when
    // another tool turned it on.
    private static List<string> FindPhysicalXInputInstanceIds() =>
    [
        .. PhysicalDevices(XUsbInterface, static _ => true),
        .. PhysicalDevices(HidInterface, static id => id.Contains("IG_", StringComparison.OrdinalIgnoreCase)),
    ];

    private static readonly Guid XUsbInterface = new("EC87F1E3-C13B-4100-B5F7-8B84D54260CB");
    private static readonly Guid HidInterface = new("4D1E55B2-F16F-11CF-88CB-001111000030");

    private static IEnumerable<string> PhysicalDevices(Guid interfaceClass, Func<string, bool> include) =>
        DeviceTree.PresentInterfaces(interfaceClass)
            .Select(DeviceTree.InstanceIdOf)
            .OfType<string>()
            .Where(id => include(id) && !DeviceTree.IsVirtual(id));

    // The one flag that matters for both clean-exit and crash recovery: turning this off restores
    // normal access to every cloaked device immediately, regardless of what's in the block list.
    // Logged once per run of failures: the caller retries a failed change.
    private volatile bool _cloakFailing;

    public bool SetCloakingEnabled(bool enabled)
    {
        try
        {
            using var device = HidHideControlDevice.TryOpen();
            // Without the driver nothing is hidden, so turning cloaking off has nothing to do.
            if (device is null)
                return !enabled;

            device.SetActive(enabled);
            if (_cloakFailing)
                AppLog.Default.Info($"HidHideBridge: cloaking {(enabled ? "on" : "off")} after earlier failures");
            _cloakFailing = false;
            return true;
        }
        catch (Exception ex)
        {
            if (!_cloakFailing)
                AppLog.Default.Warning($"HidHideBridge: failed to turn cloaking {(enabled ? "on" : "off")}; retrying", ex);
            _cloakFailing = true;
            return false;
        }
    }
}
