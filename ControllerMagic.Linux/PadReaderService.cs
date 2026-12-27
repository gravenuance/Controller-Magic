using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ControllerMagic;

// The process of controller-magic-pad.service: reads the hidden controllers as the system user that may,
// and hands their state to the app of whoever is active at the computer. It ends with the app's
// connection, and systemd then gives the controllers back to everyone.
internal sealed class PadReaderService(PadReplies replies, Func<uint, bool> isAtTheComputer, TimeProvider clock, AppLog log)
{
    public const string Argument = "--read-pads";

    // The app connects as soon as the service has started.
    private static readonly TimeSpan ClientWait = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan UserCheckInterval = TimeSpan.FromSeconds(1);

    private const int SocketOptions = 1; // SOL_SOCKET
    private const int PeerCredentials = 17; // SO_PEERCRED

    private const UnixFileMode EveryoneMayConnect =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;

    [DllImport("libsystemd.so.0")]
    private static extern int sd_uid_is_on_seat(uint uid, int requireActive, [MarshalAs(UnmanagedType.LPUTF8Str)] string seat);

    [SupportedOSPlatform("linux")]
    public static int Run()
    {
        var log = AppLog.Default;
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => Environment.Exit(0));
        using var listener = new Socket(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(PadLink.SocketPath));
        File.SetUnixFileMode(PadLink.SocketPath, EveryoneMayConnect);
        listener.Listen();

        using var reader = new Sdl3PadReader(TimeProvider.System);
        var service = new PadReaderService(
            new PadReplies(reader), uid => sd_uid_is_on_seat(uid, requireActive: 1, "seat0") > 0, TimeProvider.System, log);
        NotifyReady(Environment.GetEnvironmentVariable("NOTIFY_SOCKET"));
        service.ServeOneApp(listener, ClientWait);
        return 0;
    }

    // Tells systemd that the app can connect.
    private static void NotifyReady(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        using var socket = new Socket(AddressFamily.Unix, SocketType.Dgram, ProtocolType.Unspecified);
        // An @ stands for the zero byte of a name that is no file.
        socket.SendTo("READY=1"u8, new UnixDomainSocketEndPoint(path[0] == '@' ? $"\0{path[1..]}" : path));
    }

    // Returns when the app has gone, or when none came in time.
    internal void ServeOneApp(Socket listener, TimeSpan wait)
    {
        long start = clock.GetTimestamp();
        while (wait - clock.GetElapsedTime(start) is { Ticks: > 0 } left && listener.Poll(left, SelectMode.SelectRead))
        {
            using var client = listener.Accept();
            uint user = UserOf(client);
            if (!isAtTheComputer(user))
            {
                log.Warning($"PadReaderService: user {user} asked for the controllers without being active at the computer");
                continue;
            }

            log.Info($"PadReaderService: reading the controllers for user {user}");
            Serve(client, user);
            return;
        }

        log.Warning("PadReaderService: nobody asked for the controllers");
    }

    internal static uint UserOf(Socket client)
    {
        // The process, user and group, as the kernel saw them connect.
        Span<int> credentials = stackalloc int[3];
        client.GetRawSocketOption(SocketOptions, PeerCredentials, MemoryMarshal.AsBytes(credentials));
        return (uint)credentials[1];
    }

    private void Serve(Socket client, uint user)
    {
        client.SendTimeout = (int)PadLink.AnswerWait.TotalMilliseconds;
        byte[] request = new byte[256];
        byte[] reply = new byte[PadLink.MaxReplySize];
        long checkedUser = clock.GetTimestamp();
        try
        {
            while (true)
            {
                bool asked = client.Poll(PadLink.AnswerWait, SelectMode.SelectRead);
                if (clock.GetElapsedTime(checkedUser) >= UserCheckInterval)
                {
                    checkedUser = clock.GetTimestamp();
                    if (!isAtTheComputer(user))
                    {
                        log.Info($"PadReaderService: user {user} is no longer active at the computer");
                        return;
                    }
                }

                if (!asked)
                    continue;

                int size = client.Receive(request);
                if (size == 0)
                {
                    log.Info("PadReaderService: the app has gone");
                    return;
                }

                client.Send(reply.AsSpan(0, replies.Answer(request.AsSpan(0, size), reply)));
            }
        }
        catch (Exception ex) when (ex is SocketException or InvalidDataException)
        {
            log.Warning("PadReaderService: lost the app", ex);
        }
    }
}
