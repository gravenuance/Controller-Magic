using Tmds.DBus.Protocol;
using Xunit;

namespace ControllerMagic.Tests;

// The app's side alone, against a stand-in for GNOME Shell on a bus of its own. tests/linux-desktop runs both
// sides in the real one.
public sealed class ShellExtensionTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly PrivateBus _bus = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("cm-shell-").FullName;
    private readonly AppLog _log;
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly ShellExtension _extension;

    public ShellExtensionTests()
    {
        _log = new AppLog(Path.Combine(_dir, "app.log"), TimeProvider.System);
        _store = new SettingsStore(Path.Combine(_dir, "settings.json"), legacyPath: null, TimeProvider.System, _log);
        _settings = _store.Load();
        _extension = new ShellExtension(_bus.Address, _log);
    }

    public void Dispose()
    {
        _extension.Dispose();
        _store.Dispose();
        _bus.Dispose();
        _log.Flush();
        Directory.Delete(_dir, recursive: true);
    }

    private bool Logs(string text) => SpinWait.SpinUntil(
        () =>
        {
            _log.Flush();
            return File.Exists(_log.FilePath) && File.ReadAllText(_log.FilePath).Contains(text, StringComparison.Ordinal);
        },
        Patience);

    [Fact]
    public void AnotherDesktop_IsLeftAlone()
    {
        _extension.Connect(_settings);

        Assert.True(Logs("this desktop isn't GNOME"));
        Assert.Null(_extension.Cursor());
        Assert.Empty(_extension.Windows());
        Assert.False(_settings.HasTurnedOnShellExtension);
    }

    [Fact]
    public async Task ExtensionGnomeHasNotFoundYet_IsTriedAgainAtTheNextStart()
    {
        using var shell = await FakeShell.StartAsync(_bus.Address, knowsExtension: false);

        _extension.Connect(_settings);

        Assert.True(Logs("log out and in once"));
        Assert.Equal([ShellExtension.Uuid], shell.TurnedOn);
        Assert.False(_store.Load().HasTurnedOnShellExtension);
    }

    [Fact]
    public async Task Extension_IsTurnedOnOnlyOnce()
    {
        using var shell = await FakeShell.StartAsync(_bus.Address, knowsExtension: true);
        _extension.Connect(_settings);
        Assert.True(Logs("turned on"));

        var saved = _store.Load();
        Assert.True(saved.HasTurnedOnShellExtension);
        _extension.Dispose();
        using var next = new ShellExtension(_bus.Address, _log);
        next.Connect(saved);
        await shell.TellFocusAsync();

        Assert.True(Logs("connected"));
        Assert.Single(shell.TurnedOn);
    }

    [Fact]
    public async Task ShellThatHangs_IsNotWaitedForLong()
    {
        using var shell = await FakeShell.StartAsync(_bus.Address, knowsExtension: true);
        _extension.Connect(_settings);
        await shell.TellFocusAsync();
        Assert.True(Logs("connected"));
        Assert.Equal(new FocusedWindow(7, 70, true, 1, true, "é", "firefox"), _extension.Focus);

        Assert.Null(_extension.Cursor());

        Assert.True(Logs("no answer to Cursor"));
        // It may answer the next time.
        Assert.NotNull(_extension.Focus);
    }

    [Fact]
    public async Task NameTakenByAnotherProgram_IsLogged()
    {
        using var shell = await FakeShell.StartAsync(_bus.Address, knowsExtension: true);
        await shell.Bus.RequestNameAsync(ShellExtension.AppName, RequestNameOptions.None);

        _extension.Connect(_settings);

        Assert.True(Logs("another program has the name"));
    }

    // Turns extensions on, and never answers what is asked of the extension itself.
    private sealed class FakeShell(DBusConnection bus, bool knowsExtension) : IPathMethodHandler, IDisposable
    {
        public DBusConnection Bus => bus;

        public List<string> TurnedOn { get; } = [];

        public string Path => "/";

        public bool HandlesChildPaths => true;

        public static async Task<FakeShell> StartAsync(string address, bool knowsExtension)
        {
            var bus = new DBusConnection(address);
            await bus.ConnectAsync();
            var shell = new FakeShell(bus, knowsExtension);
            bus.AddMethodHandler(shell);
            await bus.RequestNameAsync(ShellExtension.Shell, RequestNameOptions.None);
            return shell;
        }

        // Once the app has its name, as the extension does.
        public async Task TellFocusAsync()
        {
            Assert.True(await Task.Run(() => SpinWait.SpinUntil(
                () => bus.ListServicesAsync().GetAwaiter().GetResult().Contains(ShellExtension.AppName), Patience)));
            using var writer = bus.GetMessageWriter();
            writer.WriteSignalHeader(ShellExtension.AppName, ShellExtension.ObjectPath, ShellExtension.Interface, "Focus", "tubibss");
            writer.WriteUInt64(7);
            writer.WriteUInt32(70);
            writer.WriteBool(true);
            writer.WriteInt32(1);
            writer.WriteBool(true);
            writer.WriteString("é");
            writer.WriteString("firefox");
            Assert.True(bus.TrySendMessage(writer.CreateMessage()));
        }

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            if (context.Request.MemberAsString != "EnableExtension")
            {
                context.DisposesAsynchronously = true;
                return ValueTask.CompletedTask;
            }

            TurnedOn.Add(context.Request.GetBodyReader().ReadString());
            using var writer = context.CreateReplyWriter("b");
            writer.WriteBool(knowsExtension);
            context.Reply(writer.CreateMessage());
            return ValueTask.CompletedTask;
        }

        public void Dispose() => bus.Dispose();
    }
}
