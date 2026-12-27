using System.Diagnostics.CodeAnalysis;
using Tmds.DBus.Protocol;

namespace ControllerMagic;

// The title and class are there only while the window is fullscreen.
internal sealed record FocusedWindow(
    nint Id, int ProcessId, bool IsApp, int Monitor, bool IsFullscreen, string Title, string WindowClass);

// The connector is the screen's name, such as "DP-1".
internal readonly record struct CursorPlace(int Monitor, string Connector, bool IsOnTaskbar);

// What GNOME Shell tells about the desktop through the app's own extension.
internal interface IShellExtension
{
    // Null while the extension isn't there; an Id of 0 when no window has the focus.
    FocusedWindow? Focus { get; }

    // Null when the extension isn't there or doesn't answer.
    CursorPlace? Cursor();

    // Every app window, with whether it is minimized. Null like Cursor.
    IReadOnlyDictionary<nint, bool>? Windows();

    // Returns at once and logs a failure.
    void MoveToMonitor(nint window, int monitor);
}

// Over the session bus. The extension looks out for the app's name there, and then tells it about each
// change of the window in front; the rest it answers when asked. gnome-shell/ has the other end.
// A second start of the app finds this one by the same name.
internal sealed class ShellExtension(string? busAddress, AppLog log, Func<Task<bool>> tryOpenSettings) : IShellExtension, IDisposable
{
    internal const string AppName = "io.github.gravenuance.ControllerMagic";
    internal const string ObjectPath = "/io/github/gravenuance/ControllerMagic";
    internal const string Interface = "io.github.gravenuance.ControllerMagic.Shell";
    internal const string Shell = "org.gnome.Shell";
    internal const string Uuid = "controller-magic@gravenuance.github.io";

    // It answers within a few milliseconds, unless the desktop itself hangs.
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(250);

    private readonly DBusConnection? _bus = busAddress is null ? null : new DBusConnection(busAddress);
    private volatile FocusedWindow? _focus;

    public FocusedWindow? Focus => _focus;

    // In the background, as the app works without it too.
    public void Connect(AppSettings settings)
    {
        if (_bus is null)
            log.Info("ShellExtension: no desktop session here, so windows are left alone");
        else
            _ = ConnectAsync(_bus, settings);
    }

    private async Task ConnectAsync(DBusConnection bus, AppSettings settings)
    {
        try
        {
            await bus.ConnectAsync().ConfigureAwait(false);
            // Before the app has its name, which is what the extension waits for.
            await bus.WatchSignalAsync(
                Shell, ObjectPath, Interface, "Focus", ReadFocus, OnFocus,
                ObserverFlags.EmitOnConnectionClosed | ObserverFlags.EmitOnConnectionFailed | ObserverFlags.EmitOnReaderFailed,
                emitOnCapturedContext: false).ConfigureAwait(false);
            bus.AddMethodHandler(new RunningCopy.Handler(tryOpenSettings));
            if (!await bus.TryRequestNameAsync(AppName, RequestNameOptions.None).ConfigureAwait(false))
                log.Warning($"ShellExtension: another program has the name {AppName}, so the extension won't answer this one");

            if (!settings.HasTurnedOnShellExtension)
                await TurnOnAsync(bus, settings).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException ex) when (ex.ErrorName == "org.freedesktop.DBus.Error.ServiceUnknown")
        {
            log.Info("ShellExtension: this desktop isn't GNOME, so windows are left alone");
        }
        catch (Exception ex) when (ex is DBusExceptionBase or ObjectDisposedException)
        {
            log.Warning("ShellExtension: couldn't reach the desktop, so windows are left alone", ex);
        }
    }

    // Once, so that one the user turns off stays off.
    private async Task TurnOnAsync(DBusConnection bus, AppSettings settings)
    {
        MessageBuffer Request()
        {
            using var writer = bus.GetMessageWriter();
            writer.WriteMethodCallHeader(Shell, "/org/gnome/Shell", "org.gnome.Shell.Extensions", "EnableExtension", "s");
            writer.WriteString(Uuid);
            return writer.CreateMessage();
        }

        bool found = await bus.CallMethodAsync(Request(), static (message, _) => message.GetBodyReader().ReadBool()).ConfigureAwait(false);
        if (!found)
        {
            log.Info("ShellExtension: GNOME doesn't know the extension; it looks for new ones at login, so log out and in once after installing it");
            return;
        }

        log.Info("ShellExtension: turned on");
        settings.HasTurnedOnShellExtension = true;
        settings.Save();
    }

    private static FocusedWindow ReadFocus(Message message, object? state)
    {
        var reader = message.GetBodyReader();
        return new FocusedWindow(
            (nint)reader.ReadUInt64(), (int)reader.ReadUInt32(), reader.ReadBool(), reader.ReadInt32(), reader.ReadBool(),
            reader.ReadString(), reader.ReadString());
    }

    private void OnFocus(Notification<FocusedWindow> notification)
    {
        if (notification.HasValue)
        {
            if (_focus is null)
                log.Info("ShellExtension: connected");
            _focus = notification.Value;
            return;
        }

        _focus = null;
        log.Info("ShellExtension: the connection to the desktop has ended");
    }

    public CursorPlace? Cursor() =>
        TryAsk("Cursor", static (message, _) =>
        {
            var reader = message.GetBodyReader();
            return new CursorPlace(reader.ReadInt32(), reader.ReadString(), reader.ReadBool());
        }, out var place) ? place : null;

    public IReadOnlyDictionary<nint, bool>? Windows() =>
        TryAsk("Windows", static (message, _) =>
        {
            var reader = message.GetBodyReader();
            var windows = new Dictionary<nint, bool>();
            var end = reader.ReadArrayStart(DBusType.Struct);
            while (reader.HasNext(end))
            {
                reader.AlignStruct();
                windows[(nint)reader.ReadUInt64()] = reader.ReadBool();
            }

            return windows;
        }, out var windows) ? windows : null;

    // Waits for the answer: the poll thread needs it before it reads the pad again. Never on the windows' thread.
    private bool TryAsk<T>(string method, MessageValueReader<T> reader, [NotNullWhen(true)] out T? answer)
    {
        answer = default;
        var focus = _focus;
        if (_bus is null || focus is null)
            return false;

        var call = _bus.CallMethodAsync(CreateRequest(_bus, method), reader);
        try
        {
            answer = call.WaitAsync(Patience).GetAwaiter().GetResult()!;
            return true;
        }
        catch (DBusErrorReplyException ex)
        {
            // Turned off, or the screen is locked. When it's back, it tells about the window in front first,
            // which can have happened by now.
            Interlocked.CompareExchange(ref _focus, null, focus);
            log.Info($"ShellExtension: gone for now ({ex.ErrorName})");
            return false;
        }
        catch (Exception ex) when (ex is TimeoutException or DBusExceptionBase or ObjectDisposedException)
        {
            log.Warning($"ShellExtension: no answer to {method}", ex);
            // Nobody waits for it any more, and a failure nobody looks at would be reported as a bug.
            _ = call.ContinueWith(static late => late.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            return false;
        }
    }

    public void MoveToMonitor(nint window, int monitor)
    {
        if (_bus is not null)
            _ = MoveAsync(_bus, window, monitor);
    }

    private async Task MoveAsync(DBusConnection bus, nint window, int monitor)
    {
        MessageBuffer Request()
        {
            using var writer = bus.GetMessageWriter();
            writer.WriteMethodCallHeader(Shell, ObjectPath, Interface, "MoveToMonitor", "ti");
            writer.WriteUInt64((ulong)window);
            writer.WriteInt32(monitor);
            return writer.CreateMessage();
        }

        try
        {
            await bus.CallMethodAsync(Request()).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DBusExceptionBase or ObjectDisposedException)
        {
            log.Warning("ShellExtension: couldn't move a window to the cursor's screen", ex);
        }
    }

    private static MessageBuffer CreateRequest(DBusConnection bus, string method)
    {
        using var writer = bus.GetMessageWriter();
        writer.WriteMethodCallHeader(Shell, ObjectPath, Interface, method);
        return writer.CreateMessage();
    }

    public void Dispose() => _bus?.Dispose();
}
