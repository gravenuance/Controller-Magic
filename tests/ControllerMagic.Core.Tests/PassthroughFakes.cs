using ControllerMagic;
using Microsoft.Extensions.Time.Testing;

namespace ControllerMagic.Tests;

internal sealed class FakeHidHide : IHidHide
{
    public bool IsInstalled => true;
    // Settable: cloaking is system-wide, so another tool may have turned it on.
    public bool Cloaked { get; set; }
    public int AllowListCalls { get; private set; }
    public List<string> BlockedPaths { get; } = [];
    public BlockResult NextBlockResult { get; set; } = BlockResult.AlreadyBlocked;

    public void EnsureAppAllowListed() => AllowListCalls++;

    // As in the real bridge, blocking one XInput slot blocks every XInput pad.
    public bool XInputPadsStillUnblocked { get; set; }

    public BlockResult BlockDevice(string deviceInterfacePath)
    {
        BlockedPaths.Add(deviceInterfacePath);
        if (XInputPadsStillUnblocked && PhysicalDeviceIdentity.IsXInputPlaceholderPath(deviceInterfacePath))
        {
            XInputPadsStillUnblocked = false;
            return BlockResult.NewlyBlocked;
        }

        return NextBlockResult;
    }

    // How many of the next cloak changes fail, leaving the cloak as it was.
    public int FailCloakChanges { get; set; }

    public int CloakChangeAttempts { get; private set; }

    public bool SetCloakingEnabled(bool enabled)
    {
        CloakChangeAttempts++;
        if (FailCloakChanges > 0)
        {
            FailCloakChanges--;
            return false;
        }

        Cloaked = enabled;
        return true;
    }
}

// Runs background work inline, or holds it back so a test can decide when it lands.
internal sealed class FakeBackgroundRunner
{
    private readonly Queue<(Action Action, TaskCompletionSource? Done)> _held = new();

    public bool Hold { get; set; }

    // Held work reports itself unfinished until RunHeld, as real background work would.
    public bool HeldWorkPending { get; set; }

    public int HeldCount => _held.Count;

    public Task Run(Action action)
    {
        if (Hold)
        {
            var done = HeldWorkPending ? new TaskCompletionSource() : null;
            _held.Enqueue((action, done));
            return done?.Task ?? Task.CompletedTask;
        }

        action();
        return Task.CompletedTask;
    }

    public void RunHeld()
    {
        while (_held.TryDequeue(out var held))
        {
            held.Action();
            held.Done?.SetResult();
        }
    }
}

internal sealed class PassthroughHarness
{
    public static readonly PhysicalDeviceIdentity Device = new(@"\\?\hid#vid_054c&pid_0ce6#fake", 0x054C, 0x0CE6);
    public static readonly PadConnection Pad = new("DualSense", Device, Serial: 1);
    public static readonly PadConnection OtherPad =
        new("Pro Controller", new PhysicalDeviceIdentity(@"\\?\hid#vid_057e&pid_2009#fake", 0x057E, 0x2009), Serial: 2);

    public FakeHidHide HidHide { get; } = new();
    public FakeTimeProvider Clock { get; } = new();
    public FakeBackgroundRunner Runner { get; } = new();
    public bool SettingOn { get; set; } = true;
    public bool HidHideInstalled { get; set; } = true;
    public GamepadPassthroughController Controller { get; }

    public PassthroughHarness()
    {
        Controller = new GamepadPassthroughController(
            HidHide, Clock, () => SettingOn, Runner.Run,
            _ => new DriverStatus(HidHideInstalled, NetworkAvailable: true),
            userObjectCount: () => 0, logResourceUsage: _ => { });
    }

    public void TickWithPad() => Controller.Tick([Pad]);

    public void TickWithoutPad() => Controller.Tick([]);

    public void TickWithBoth() => Controller.Tick([Pad, OtherPad]);
}
