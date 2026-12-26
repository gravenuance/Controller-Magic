using System.Reflection;
using System.Runtime.InteropServices;

// libc is a system library; never look for it next to the app.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace ControllerMagic;

internal static class Program
{
    private static int Main()
    {
        try
        {
            return Run();
        }
        finally
        {
            // The log is written by a background task that the exit would cut short.
            AppLog.Default.Flush();
        }
    }

    private static int Run()
    {
        var log = AppLog.Default;
        var reporter = new UnhandledExceptionReporter(log, TimeProvider.System, _ =>
            Console.Error.WriteLine($"Controller Magic crashed. Details are in {log.FilePath}"));
        reporter.Attach();

        try
        {
            // A second start quietly exits, as on Windows.
            using var instance = InstanceFile.TryAcquire(AppPaths.Cache().Path);
            return instance is null ? 0 : RunOnlyCopy(log);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("Couldn't start", ex);
            Console.Error.WriteLine($"Controller Magic can't start: {ex.Message}");
            return 1;
        }
    }

    private static int RunOnlyCopy(AppLog log)
    {
        string? version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        log.Info($"Controller Magic {version} for Linux starting from {Environment.ProcessPath}");
        log.Info($"Not on Linux yet: {NotOnLinuxYet.Features}");

        using var device = TryCreateDevice(log);
        if (device is null)
            return 1;

        if (Environment.ProcessPath is { } executable)
            new Autostart(AppPaths.LinuxConfig(), executable, log).Initialize(AppSettings.Instance);

        // Before the poller starts SDL, which would otherwise take these signals for itself.
        using var stop = new ManualResetEventSlim();
        void OnSignal(PosixSignalContext context)
        {
            context.Cancel = true;
            stop.Set();
        }
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnSignal);
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnSignal);

        using var poller = LinuxPoller.Create(new UinputDesktopInput(device.Write, Thread.Sleep), new SoundServer());
        poller.Start();
        stop.Wait();
        poller.Stop();
        log.Info("Controller Magic stopped");
        return 0;
    }

    private static UinputDevice? TryCreateDevice(AppLog log)
    {
        try
        {
            return new UinputDevice();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("No virtual mouse and keyboard, so a controller can't control anything", ex);
            Console.Error.WriteLine(
                $"Controller Magic can't start: it isn't allowed to create a virtual mouse and keyboard through {UinputDevice.DevicePath}. Details are in {log.FilePath}");
            return null;
        }
    }
}
