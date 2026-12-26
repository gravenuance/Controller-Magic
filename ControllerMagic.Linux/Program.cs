using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

// libc is a system library; never look for it next to the app.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace ControllerMagic;

internal static class Program
{
    // What a signal asks the running copy to do. Until there is a tray menu, two of them stand in for
    // it: `killall -USR1 controller-magic` pauses or resumes, and -USR2 restarts.
    private enum Request
    {
        TogglePause,
        Restart,
        Stop,
    }

    // .NET has no names for these; the numbers are Linux's own on x64 and Arm.
    private const PosixSignal SigUsr1 = (PosixSignal)10;
    private const PosixSignal SigUsr2 = (PosixSignal)12;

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

        // First, as a signal nobody listens for ends the app, and SDL would take over the first two. Until
        // the end, so that one during a restart counts too.
        using var requests = new BlockingCollection<Request>();
        PosixSignalRegistration On(PosixSignal signal, Request request) => PosixSignalRegistration.Create(signal, context =>
        {
            context.Cancel = true;
            requests.Add(request);
        });
        using var terminate = On(PosixSignal.SIGTERM, Request.Stop);
        using var interrupt = On(PosixSignal.SIGINT, Request.Stop);
        using var pause = On(SigUsr1, Request.TogglePause);
        using var restart = On(SigUsr2, Request.Restart);

        try
        {
            Request? end;
            using (var instance = InstanceFile.TryAcquire(AppPaths.Cache().Path))
            {
                // A second start quietly exits, as on Windows.
                if (instance is null)
                    return 0;

                end = RunOnlyCopy(log, requests);
            }

            if (end is null)
                return 1;

            // Only once the file is unlocked, or the new copy exits as a second one.
            return end == Request.Restart && !requests.Contains(Request.Stop) && !TryRelaunch(log) ? 1 : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Error("Couldn't start", ex);
            Console.Error.WriteLine($"Controller Magic can't start: {ex.Message}");
            return 1;
        }
    }

    // Returns what ended it, or null when it couldn't start.
    private static Request? RunOnlyCopy(AppLog log, BlockingCollection<Request> requests)
    {
        string? version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        log.Info($"Controller Magic {version} for Linux starting from {Environment.ProcessPath}");
        log.Info($"Not on Linux yet: {NotOnLinuxYet.Features}");

        using var device = TryCreateDevice(log);
        if (device is null)
            return null;

        if (Environment.ProcessPath is { } executable)
            new Autostart(AppPaths.LinuxConfig(), executable, log).Initialize(AppSettings.Instance);

        using var poller = LinuxPoller.Create(new UinputDesktopInput(device.Write, Thread.Sleep), new SoundServer());
        poller.Start();
        Request request;
        while ((request = requests.Take()) == Request.TogglePause)
        {
            // Not saved: a restart always comes back running.
            poller.Paused = !poller.Paused;
            log.Info(poller.Paused ? "Paused" : "Resumed");
        }

        poller.Stop();
        log.Info(request == Request.Restart ? "Controller Magic is restarting" : "Controller Magic stopped");
        return request;
    }

    private static bool TryRelaunch(AppLog log)
    {
        // Before the new copy writes to the same file.
        log.Flush();
        try
        {
            Process.Start(Environment.ProcessPath!)?.Dispose();
            return true;
        }
        catch (Win32Exception ex)
        {
            log.Error("Couldn't start again", ex);
            return false;
        }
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
