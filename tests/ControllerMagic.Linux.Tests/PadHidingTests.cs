using System.Drawing;
using System.Net.Sockets;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

// Hiding and the pad reader's process, over a real socket; only systemd and the controllers are fakes.
public sealed class PadHidingTests : IDisposable
{
    private static readonly PadConnection DualSense =
        new("DualSense Wireless Controller", new PhysicalDeviceIdentity("/dev/input/event7", 0x054C, 0x0CE6), Serial: 1);

    private static readonly PadConnection ProController =
        new("Pro Controller", new PhysicalDeviceIdentity("/dev/hidraw3", 0x057E, 0x2009), Serial: 2);

    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private readonly string _dir = Directory.CreateTempSubdirectory("cm-hiding-").FullName;
    private readonly AppLog _log;
    private readonly Socket _listener = new(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);
    private readonly FakePadReader _pads = new();
    private readonly FakeTimeProvider _clock = new();
    private readonly List<string> _systemctl = [];
    private volatile bool _atTheComputer = true;
    private bool _systemctlFails;

    public PadHidingTests()
    {
        _log = new AppLog(Path.Combine(_dir, "app.log"), TimeProvider.System);
        _listener.Bind(new UnixDomainSocketEndPoint(SocketPath));
        _listener.Listen();
    }

    private string SocketPath => Path.Combine(_dir, "pad.sock");

    public void Dispose()
    {
        _listener.Dispose();
        _log.Flush();
        Directory.Delete(_dir, recursive: true);
    }

    private PadHiding NewHiding() => new(
        arguments =>
        {
            _systemctl.Add(string.Join(' ', arguments));
            return _systemctlFails ? throw new InvalidOperationException("Access denied") : "";
        },
        Path.Combine(_dir, "missing.service"),
        RecordPath);

    private string RecordPath => Path.Combine(_dir, "hiding-record");

    // With a service that fails to give the controllers back this many times: systemd still calls the stop a success.
    private PadHiding NewHidingThatLeavesSome(int failures)
    {
        bool runs = false;
        return new PadHiding(
            arguments =>
            {
                _systemctl.Add(arguments[1]);
                if (arguments[1] == "start")
                    File.WriteAllText(RecordPath, "");
                else if (runs && failures-- <= 0)
                    File.Delete(RecordPath);
                runs = arguments[1] == "start";
                return "";
            },
            Path.Combine(_dir, "missing.service"),
            RecordPath);
    }

    private Task StartService() => Task.Run(() =>
        new PadReaderService(new PadReplies(_pads), _ => _atTheComputer, _clock, _log).ServeOneApp(_listener, Soon));

    private RemotePadReader Connect() => RemotePadReader.Connect(SocketPath);

    [Fact]
    public async Task RemoteReader_GivesWhatTheServiceReads()
    {
        var service = StartService();
        _pads.Show(
            new PadState { IsConnected = true, LeftThumbX = -32768, RightThumbY = 1234, LeftTrigger = 200, Buttons = PadButtons.A | PadButtons.DPadUp, TouchActive = true, TouchX = 0.25f, TouchY = 0.75f, Touch2Active = true, Touch2X = 0.6f, Touch2Y = 0.4f },
            active: ProController, DualSense, ProController);
        _pads.BluetoothAddress = 0x001122334455;
        _pads.Battery = BatteryLevel.Low;
        _pads.ReportsStopped = true;

        using (var remote = Connect())
        {
            remote.PumpEvents();
            bool found = remote.TryGetLatest(out var state);

            Assert.True(found);
            Assert.Equal((-32768, 1234, 200), (state.LeftThumbX, state.RightThumbY, state.LeftTrigger));
            Assert.Equal(PadButtons.A | PadButtons.DPadUp, state.Buttons);
            Assert.Equal((true, 0.25f, 0.75f), (state.TouchActive, state.TouchX, state.TouchY));
            Assert.Equal((true, 0.6f, 0.4f), (state.Touch2Active, state.Touch2X, state.Touch2Y));
            Assert.Equal([DualSense, ProController], remote.Connections);
            Assert.Equal(ProController, remote.ActiveConnection);
            Assert.Equal(0x001122334455UL, remote.BluetoothAddress);
            Assert.Equal(BatteryLevel.Low, remote.Battery);
            Assert.True(remote.ReportsStopped);
        }

        await service.WaitAsync(Soon, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RemoteReader_FollowsControllersThatComeAndGo()
    {
        var service = StartService();
        using (var remote = Connect())
        {
            bool foundFirst = remote.TryGetLatest(out _);
            _pads.Show(new PadState { IsConnected = true }, active: DualSense, DualSense);
            bool foundSecond = remote.TryGetLatest(out _);
            remote.TryGetLatest(out _);
            var active = remote.ActiveConnection;
            _pads.Show(default, active: null);
            bool foundLast = remote.TryGetLatest(out _);

            Assert.Equal((false, true, false), (foundFirst, foundSecond, foundLast));
            Assert.Equal(DualSense, active);
            Assert.Null(remote.ActiveConnection);
            Assert.Empty(remote.Connections);
            Assert.False(remote.IsLost);
        }

        await service.WaitAsync(Soon, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RemoteReader_PassesTheLightsOn()
    {
        var service = StartService();
        using (var remote = Connect())
        {
            remote.SetLightbar(Color.FromArgb(0x40, 0x18, 0x02));
            remote.SetPlayerLights(0x15);
            remote.TryGetLatest(out _);
            var held = _pads.Lightbar;
            remote.ReleaseLightbar();
            remote.TryGetLatest(out _);

            Assert.Equal(Color.FromArgb(0x40, 0x18, 0x02), held);
            Assert.Null(_pads.Lightbar);
            Assert.Equal(0x15, _pads.PlayerLights);
        }

        await service.WaitAsync(Soon, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RemoteReader_WhenTheServiceEnds_HasNoControllerAndSaysItIsLost()
    {
        _pads.Show(new PadState { IsConnected = true }, active: DualSense, DualSense);
        var service = StartService();
        using var remote = Connect();
        remote.TryGetLatest(out _);

        // As at a switch to another user.
        _atTheComputer = false;
        _clock.Advance(TimeSpan.FromSeconds(1));
        remote.TryGetLatest(out _);
        await service.WaitAsync(Soon, TestContext.Current.CancellationToken);
        bool found = remote.TryGetLatest(out _);

        Assert.False(found);
        Assert.True(remote.IsLost);
        Assert.Null(remote.ActiveConnection);
        Assert.Empty(remote.Connections);
    }

    [Fact]
    public async Task Service_TurnsAwayWhoIsNotAtTheComputer()
    {
        _pads.Show(new PadState { IsConnected = true }, active: DualSense, DualSense);
        _atTheComputer = false;
        using var stranger = Connect();
        var service = StartService();

        bool found = await Task.Run(() => stranger.TryGetLatest(out _), TestContext.Current.CancellationToken);
        _atTheComputer = true;
        bool foundLater;
        using (var user = Connect())
            foundLater = user.TryGetLatest(out _);

        Assert.False(found);
        Assert.True(foundLater);
        await service.WaitAsync(Soon, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Service_GivenSomethingElseThanARequest_Ends()
    {
        var service = StartService();
        using var socket = new Socket(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), TestContext.Current.CancellationToken);

        await socket.SendAsync("hello"u8.ToArray(), TestContext.Current.CancellationToken);

        await service.WaitAsync(Soon, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Service_NobodyComes_Ends() =>
        new PadReaderService(new PadReplies(_pads), _ => true, TimeProvider.System, _log)
            .ServeOneApp(_listener, TimeSpan.FromMilliseconds(50));

    [Fact]
    public void UserOf_IsWhoConnected()
    {
        using var remote = Connect();
        using var client = _listener.Accept();

        using var id = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/id", ["-u"]) { RedirectStandardOutput = true })!;
        Assert.Equal(id.StandardOutput.ReadToEnd().Trim(), $"{PadReaderService.UserOf(client)}");
    }

    [Fact]
    public void Hiding_StartsAndStopsTheService()
    {
        var hiding = NewHiding();

        bool hidden = hiding.SetCloakingEnabled(true);
        bool on = hiding.IsOn;
        bool restored = hiding.SetCloakingEnabled(false);

        Assert.Equal((true, true, true, false), (hidden, on, restored, hiding.IsOn));
        Assert.Equal(
            ["--no-ask-password start controller-magic-pad.service", "--no-ask-password stop controller-magic-pad.service"],
            _systemctl);
    }

    // Or the poll thread would take the reader's end for a failure.
    [Fact]
    public void Hiding_IsOffBeforeTheServiceStops()
    {
        PadHiding? hiding = null;
        var wasOn = new List<bool>();
        hiding = new PadHiding(_ =>
        {
            wasOn.Add(hiding!.IsOn);
            return "";
        }, "missing.service", RecordPath);

        hiding.SetCloakingEnabled(true);
        hiding.SetCloakingEnabled(false);

        Assert.Equal([false, false], wasOn);
    }

    // The service still has the controllers then, so they are still read from it.
    [Fact]
    public void Hiding_WhenItCannotStop_StaysOn()
    {
        var hiding = NewHiding();
        hiding.SetCloakingEnabled(true);
        _systemctlFails = true;

        bool restored = hiding.SetCloakingEnabled(false);

        Assert.False(restored);
        Assert.True(hiding.IsOn);
    }

    // Stopping a stopped service does nothing, so only another run of it gives them back.
    [Fact]
    public void Hiding_WhenAControllerDidNotComeBack_RunsTheServiceOnceMore()
    {
        int lost = 0;
        var hiding = NewHidingThatLeavesSome(failures: 1);
        hiding.Lost += () => lost++;
        hiding.SetCloakingEnabled(true);

        bool restored = hiding.SetCloakingEnabled(false);

        Assert.True(restored);
        Assert.Equal(["start", "stop", "start", "stop"], _systemctl);
        Assert.Equal(0, lost);
    }

    [Fact]
    public void Hiding_WhenAControllerStaysAway_IsOffAndAsksToBeUndoneAgain()
    {
        int lost = 0;
        var hiding = NewHidingThatLeavesSome(failures: 2);
        hiding.Lost += () => lost++;
        hiding.SetCloakingEnabled(true);

        bool restored = hiding.SetCloakingEnabled(false);
        bool on = hiding.IsOn;
        bool restoredLater = hiding.SetCloakingEnabled(false);

        Assert.Equal((false, false, true), (restored, on, restoredLater));
        Assert.Equal(1, lost);
        Assert.False(File.Exists(RecordPath));
    }

    [Fact]
    public void Hiding_WhenItCannotStartAndLeavesAControllerAway_AsksToBeUndone()
    {
        int lost = 0;
        var hiding = NewHiding();
        hiding.Lost += () => lost++;
        _systemctlFails = true;

        hiding.SetCloakingEnabled(true);
        int lostWithNothingLeft = lost;
        File.WriteAllText(RecordPath, "");
        bool hidden = hiding.SetCloakingEnabled(true);

        Assert.False(hidden);
        Assert.Equal((0, 1), (lostWithNothingLeft, lost));
    }

    [Fact]
    public async Task LinuxReader_ReadsThroughTheServiceWhileHiding()
    {
        _pads.Show(new PadState { IsConnected = true }, active: ProController, ProController);
        var here = new List<FakePadReader>();
        var hiding = NewHiding();
        using var reader = new LinuxPadReader(hiding, () => ReadHere(here), Connect);

        var before = Read(reader);
        hiding.SetCloakingEnabled(true);
        var service = StartService();
        var during = Read(reader);
        hiding.SetCloakingEnabled(false);
        var after = Read(reader);
        await service.WaitAsync(Soon, TestContext.Current.CancellationToken);

        Assert.Equal((DualSense, ProController, DualSense), (before, during, after));
        Assert.Equal([true, false], here.Select(pads => pads.IsDisposed));
    }

    [Fact]
    public void LinuxReader_WhenTheServiceIsNotThere_ReportsItLostAndReadsHere()
    {
        _listener.Dispose();
        int lost = 0;
        var hiding = NewHiding();
        hiding.Lost += () => lost++;
        hiding.SetCloakingEnabled(true);
        using var reader = new LinuxPadReader(hiding, () => ReadHere([]), Connect);

        var pad = Read(reader);
        Read(reader);

        Assert.Equal(DualSense, pad);
        Assert.Equal(1, lost);
        Assert.False(hiding.IsOn);
    }

    [Fact]
    public void LinuxReader_WhenTheServiceDies_ReportsItLostAndReadsHereAgain()
    {
        int lost = 0;
        var hiding = NewHiding();
        hiding.Lost += () => lost++;
        hiding.SetCloakingEnabled(true);
        using var reader = new LinuxPadReader(hiding, () => ReadHere([]), Connect);
        reader.PumpEvents();
        _listener.Accept().Dispose();

        reader.TryGetLatest(out _);
        var pad = Read(reader);

        Assert.Equal(1, lost);
        Assert.Equal(DualSense, pad);
    }

    private static FakePadReader ReadHere(List<FakePadReader> made)
    {
        var pads = new FakePadReader();
        pads.Show(new PadState { IsConnected = true }, active: DualSense, DualSense);
        made.Add(pads);
        return pads;
    }

    private static PadConnection? Read(LinuxPadReader reader)
    {
        reader.PumpEvents();
        reader.TryGetLatest(out _);
        return reader.ActiveConnection;
    }

    private sealed class FakePadReader : IPadReader
    {
        private PadState _state;

        public PadConnection? ActiveConnection { get; private set; }
        public IReadOnlyList<PadConnection> Connections { get; private set; } = [];
        public ulong? BluetoothAddress { get; set; }
        public BatteryLevel Battery { get; set; }
        public bool ReportsStopped { get; set; }
        public Color? Lightbar { get; private set; }
        public byte PlayerLights { get; private set; }
        public bool IsDisposed { get; private set; }

        public void Show(PadState state, PadConnection? active, params PadConnection[] pads) =>
            (_state, ActiveConnection, Connections) = (state, active, pads);

        public void SetLightbar(Color color) => Lightbar = color;

        public void ReleaseLightbar() => Lightbar = null;

        public void SetPlayerLights(byte mask) => PlayerLights = mask;

        public void PumpEvents()
        {
        }

        public bool TryGetLatest(out PadState state)
        {
            state = _state;
            return ActiveConnection is not null;
        }

        public void Dispose() => IsDisposed = true;
    }
}
