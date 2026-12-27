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
    private int _settingsOpened;
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _hasDesktop = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ShellExtensionTests()
    {
        _log = new AppLog(Path.Combine(_dir, "app.log"), TimeProvider.System);
        _store = new SettingsStore(Path.Combine(_dir, "settings.json"), legacyPath: null, TimeProvider.System, _log);
        _settings = _store.Load();
        _extension = new ShellExtension(_bus.Address, _log, OpenSettings);
    }

    public void Dispose()
    {
        _extension.Dispose();
        _store.Dispose();
        _bus.Dispose();
        _log.Flush();
        Directory.Delete(_dir, recursive: true);
    }

    private async Task<bool> OpenSettings()
    {
        _asked.SetResult();
        bool opens = await _hasDesktop.Task.ConfigureAwait(false);
        _settingsOpened += opens ? 1 : 0;
        return opens;
    }

    // Without holding the test's own thread, which the stand-in answers on.
    private async Task AssertLogsAsync(string text)
    {
        string written = "";
        await Task.Run(() => SpinWait.SpinUntil(
            () =>
            {
                _log.Flush();
                written = File.Exists(_log.FilePath) ? File.ReadAllText(_log.FilePath) : "";
                return written.Contains(text, StringComparison.Ordinal);
            },
            Patience)).ConfigureAwait(false);
        Assert.Contains(text, written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherDesktop_IsLeftAlone()
    {
        _extension.Connect(_settings);

        await AssertLogsAsync("this desktop isn't GNOME");
        Assert.Null(_extension.Cursor());
        Assert.Null(_extension.Windows());
        Assert.False(_settings.HasTurnedOnShellExtension);
    }

    [Fact]
    public async Task ExtensionGnomeHasNotFoundYet_IsTriedAgainAtTheNextStart()
    {
        using var shell = new FakeShell(_bus.Address, knowsExtension: false);
        await shell.StartAsync();

        _extension.Connect(_settings);

        await AssertLogsAsync("log out and in once");
        Assert.Equal([ShellExtension.Uuid], shell.TurnedOn);
        Assert.False(_store.Load().HasTurnedOnShellExtension);
    }

    [Fact]
    public async Task Extension_IsTurnedOnOnlyOnce()
    {
        using var shell = new FakeShell(_bus.Address, knowsExtension: true);
        await shell.StartAsync();
        _extension.Connect(_settings);
        await AssertLogsAsync("turned on");

        var saved = _store.Load();
        Assert.True(saved.HasTurnedOnShellExtension);
        _extension.Dispose();
        using var next = new ShellExtension(_bus.Address, _log, OpenSettings);
        next.Connect(saved);
        await shell.TellFocusAsync();

        await AssertLogsAsync("connected");
        Assert.Single(shell.TurnedOn);
    }

    [Fact]
    public async Task ShellThatHangs_IsNotWaitedForLong()
    {
        using var shell = new FakeShell(_bus.Address, knowsExtension: true);
        await shell.StartAsync();
        _extension.Connect(_settings);
        await shell.TellFocusAsync();
        await AssertLogsAsync("connected");
        Assert.Equal(new FocusedWindow(7, 70, true, 1, true, "é", "firefox"), _extension.Focus);

        Assert.Null(_extension.Cursor());
        Assert.Null(_extension.Windows());

        await AssertLogsAsync("no answer to Cursor");
        // It may answer the next time.
        Assert.NotNull(_extension.Focus);
    }

    [Fact]
    public async Task SecondStart_OpensTheSettingsOfTheRunningCopy()
    {
        _extension.Connect(_settings);
        await AssertLogsAsync("this desktop isn't GNOME");

        // While that one is still starting.
        var asked = RunningCopy.TryOpenSettingsAsync(_bus.Address, Patience);
        await _asked.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);
        Assert.False(asked.IsCompleted);
        _hasDesktop.SetResult(true);

        Assert.True(await asked.ConfigureAwait(true));
        Assert.Equal(1, _settingsOpened);
    }

    [Fact]
    public async Task SecondStart_HearsThatTheRunningCopyHasNoDesktop()
    {
        _hasDesktop.SetResult(false);
        _extension.Connect(_settings);
        await AssertLogsAsync("this desktop isn't GNOME");

        Assert.False(await RunningCopy.TryOpenSettingsAsync(_bus.Address, Patience));
    }

    [Fact]
    public async Task SecondStart_WithNobodyToAsk_SaysSo()
    {
        Assert.False(await RunningCopy.TryOpenSettingsAsync(busAddress: null, Patience));
        Assert.False(await RunningCopy.TryOpenSettingsAsync($"unix:path={_dir}/no-bus", Patience));
        Assert.False(await RunningCopy.TryOpenSettingsAsync(_bus.Address, Patience));
    }

    [Fact]
    public async Task SecondStart_DoesNotWaitForACopyThatHangs()
    {
        using var hanging = new FakeShell(_bus.Address, knowsExtension: true);
        await hanging.StartAsync();
        await hanging.Bus.RequestNameAsync(ShellExtension.AppName, RequestNameOptions.None);

        Assert.False(await RunningCopy.TryOpenSettingsAsync(_bus.Address, TimeSpan.FromMilliseconds(50)));
    }

    [Fact]
    public async Task NameTakenByAnotherProgram_IsLogged()
    {
        using var shell = new FakeShell(_bus.Address, knowsExtension: true);
        await shell.StartAsync();
        await shell.Bus.RequestNameAsync(ShellExtension.AppName, RequestNameOptions.None);

        _extension.Connect(_settings);

        await AssertLogsAsync("another program has the name");
    }

    // Turns extensions on, and never answers what is asked of the extension itself.
    private sealed class FakeShell(string address, bool knowsExtension) : IPathMethodHandler, IDisposable
    {
        public DBusConnection Bus { get; } = new(address);

        public List<string> TurnedOn { get; } = [];

        public string Path => "/";

        public bool HandlesChildPaths => true;

        public async Task StartAsync()
        {
            await Bus.ConnectAsync().ConfigureAwait(false);
            Bus.AddMethodHandler(this);
            await Bus.RequestNameAsync(ShellExtension.Shell, RequestNameOptions.None).ConfigureAwait(false);
        }

        // Once the app has its name, as the extension does.
        public async Task TellFocusAsync()
        {
            Assert.True(await Task.Run(() => SpinWait.SpinUntil(
                () => Bus.ListServicesAsync().GetAwaiter().GetResult().Contains(ShellExtension.AppName), Patience)).ConfigureAwait(false));
            using var writer = Bus.GetMessageWriter();
            writer.WriteSignalHeader(ShellExtension.AppName, ShellExtension.ObjectPath, ShellExtension.Interface, "Focus", "tubibss");
            writer.WriteUInt64(7);
            writer.WriteUInt32(70);
            writer.WriteBool(true);
            writer.WriteInt32(1);
            writer.WriteBool(true);
            writer.WriteString("é");
            writer.WriteString("firefox");
            Assert.True(Bus.TrySendMessage(writer.CreateMessage()));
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

        public void Dispose() => Bus.Dispose();
    }
}
