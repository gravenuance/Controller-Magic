using Tmds.DBus.Protocol;

namespace ControllerMagic;

// How a second start reaches the copy that runs already, over the session bus: the way desktops bring up an
// app they know to be running. It leads to the Settings window where a desktop has no tray.
internal static class RunningCopy
{
    private const string Interface = "org.freedesktop.Application";

    // False when there is no bus, no copy on it that answers in time, or none that can show a window.
    public static async Task<bool> TryOpenSettingsAsync(string? busAddress, TimeSpan patience)
    {
        if (busAddress is null)
            return false;

        using var bus = new DBusConnection(busAddress);
        try
        {
            await AskAsync(bus).WaitAsync(patience).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or DBusExceptionBase)
        {
            return false;
        }
    }

    private static async Task AskAsync(DBusConnection bus)
    {
        MessageBuffer Request()
        {
            using var writer = bus.GetMessageWriter();
            writer.WriteMethodCallHeader(ShellExtension.AppName, ShellExtension.ObjectPath, Interface, "Activate", "a{sv}");
            writer.WriteDictionaryEnd(writer.WriteDictionaryStart());
            return writer.CreateMessage();
        }

        await bus.ConnectAsync().ConfigureAwait(false);
        await bus.CallMethodAsync(Request()).ConfigureAwait(false);
    }

    // The running copy's side.
    internal sealed class Handler(Func<bool> tryOpenSettings) : IPathMethodHandler
    {
        public string Path => ShellExtension.ObjectPath;

        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            if (context.Request is { InterfaceAsString: Interface, MemberAsString: "Activate" })
            {
                if (tryOpenSettings())
                {
                    using var writer = context.CreateReplyWriter(null);
                    context.Reply(writer.CreateMessage());
                }
                else
                {
                    context.ReplyError("org.freedesktop.DBus.Error.Failed", "There is no desktop here to open Settings on");
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}
