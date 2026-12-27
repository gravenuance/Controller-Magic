using System.Diagnostics;

namespace ControllerMagic.Tests;

// A D-Bus of the test's own.
internal sealed class PrivateBus : IDisposable
{
    private readonly Process _daemon;

    public PrivateBus()
    {
        _daemon = Process.Start(new ProcessStartInfo("/usr/bin/dbus-daemon", ["--session", "--nofork", "--print-address"]) { RedirectStandardOutput = true })!;
        Address = _daemon.StandardOutput.ReadLine() ?? throw new InvalidOperationException("dbus-daemon didn't start");
    }

    public string Address { get; }

    public void Dispose()
    {
        _daemon.Kill();
        _daemon.WaitForExit();
        _daemon.Dispose();
    }
}
