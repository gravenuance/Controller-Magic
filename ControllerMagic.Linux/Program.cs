using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Tmds.DBus.Protocol;

// libc is a system library; never look for it next to the app.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace ControllerMagic;

internal static class Program
{
    // The tray menu's items for a terminal, or a desktop without a tray: `killall -USR1 controller-magic`
    // pauses or resumes, and -USR2 restarts.
    // .NET has no names for these; the numbers are Linux's own on x64 and Arm.
    private const PosixSignal SigUsr1 = (PosixSignal)10;
    private const PosixSignal SigUsr2 = (PosixSignal)12;

    // For a running copy to answer a second start.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private static int Main(string[] args)
    {
        try
        {
            return args is [PadReaderService.Argument] && OperatingSystem.IsLinux() ? PadReaderService.Run() : Run();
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
        var reporter = new UnhandledExceptionReporter(log, TimeProvider.System, notice =>
            Console.Error.WriteLine(notice == ExceptionNotice.Survived
                ? $"Something went wrong; Controller Magic kept running. Details are in {log.FilePath}"
                : $"Controller Magic crashed. Details are in {log.FilePath}"));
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
                if (instance is null)
                {
                    if (!RunningCopy.TryOpenSettingsAsync(DBusAddress.Session, Patience).GetAwaiter().GetResult())
                        Console.Error.WriteLine("Controller Magic is already running, but it couldn't be asked to open its Settings");
                    return 0;
                }

                end = RunOnlyCopy(log, reporter, requests);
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
    private static Request? RunOnlyCopy(AppLog log, UnhandledExceptionReporter reporter, BlockingCollection<Request> requests)
    {
        string? version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        log.Info($"Controller Magic {version} for Linux starting from {Environment.ProcessPath}");

        using var device = TryCreateDevice(log);
        if (device is null)
            return null;

        var settings = AppSettings.Instance;
        var autostart = new Autostart(AppPaths.LinuxConfig(), Environment.ProcessPath!, log);
        autostart.Initialize(settings);

        // A second start can come before the windows are ready, and waits for them.
        var started = new TaskCompletionSource<DesktopUi?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = new ShellExtension(
            DBusAddress.Session, log, async () => await started.Task.ConfigureAwait(false) is { } running && running.TryShowSettings());
        shell.Connect(settings);
        var hiding = new PadHiding();
        using var poller = LinuxPoller.Create(new UinputDesktopInput(device.Write, Thread.Sleep), new SoundServer(), shell, hiding);
        poller.Start();
        using var ui = DesktopUi.TryStart(settings, poller, autostart, hiding, requests.Add, shell, reporter, log);
        started.SetResult(ui);
        var end = ui is null ? Serve(requests, poller, _ => { }, log) : ServeBeside(ui, requests, poller, log);

        poller.Stop();
        log.Info(end == Request.Restart ? "Controller Magic is restarting" : "Controller Magic stopped");
        return end;
    }

    // The windows need the main thread, so the requests are taken on another.
    private static Request ServeBeside(DesktopUi ui, BlockingCollection<Request> requests, ControllerPoller poller, AppLog log)
    {
        var serving = Task.Run(() =>
        {
            try
            {
                return Serve(requests, poller, ui.ShowPaused, log);
            }
            finally
            {
                ui.Stop();
            }
        });
        ui.Run();
        return serving.GetAwaiter().GetResult();
    }

    // Returns the request that ends the app.
    private static Request Serve(BlockingCollection<Request> requests, ControllerPoller poller, Action<bool> showPaused, AppLog log)
    {
        Request request;
        while ((request = requests.Take()) == Request.TogglePause)
        {
            // Not saved: a restart always comes back running.
            bool paused = !poller.Paused;
            poller.Paused = paused;
            showPaused(paused);
            log.Info(paused ? "Paused" : "Resumed");
        }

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
