using System.Drawing;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ControllerMagic;

// The controllers while they are hidden, read by the pad reader of controller-magic-pad.service. Once it
// stops answering, it is lost for good and there are no controllers.
internal sealed class RemotePadReader : IPadReader
{
    private readonly Socket _socket;
    private readonly byte[] _message = new byte[PadLink.MaxReplySize];
    private PadRequest _request = new() { Version = PadLink.Version };
    private PadReply _reply;
    private PadConnection[] _pads = [];

    // Takes over a connected socket.
    internal RemotePadReader(Socket socket)
    {
        _socket = socket;
        socket.SendTimeout = socket.ReceiveTimeout = (int)PadLink.AnswerWait.TotalMilliseconds;
    }

    // Throws SocketException when nobody listens.
    public static RemotePadReader Connect(string path)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);
        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(path));
            return new RemotePadReader(socket);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public bool IsLost { get; private set; }

    public PadConnection? ActiveConnection => _reply.State.IsConnected ? _pads[_reply.ActivePad] : null;

    public IReadOnlyList<PadConnection> Connections => _pads;

    public ulong? BluetoothAddress => _reply.BluetoothAddress is not 0 and var address ? address : null;

    public BatteryLevel Battery => _reply.Battery;

    public bool ReportsStopped => _reply.ReportsStopped;

    public void SetLightbar(Color color) =>
        (_request.HoldsLightbar, _request.Red, _request.Green, _request.Blue) = (true, color.R, color.G, color.B);

    public void ReleaseLightbar() => _request.HoldsLightbar = false;

    public void SetPlayerLights(byte mask) => _request.PlayerLights = mask;

    // The reader pumps when it is asked.
    public void PumpEvents()
    {
    }

    public bool TryGetLatest(out PadState state)
    {
        if (!IsLost)
        {
            try
            {
                Ask();
            }
            catch (Exception ex) when (ex is SocketException or InvalidDataException or JsonException)
            {
                AppLog.Default.Warning("RemotePadReader: the pad reader stopped answering", ex);
                IsLost = true;
                _reply = default;
                _pads = [];
            }
        }

        state = _reply.State;
        return state.IsConnected;
    }

    private void Ask()
    {
        _request.KnownPadList = _reply.PadListVersion;
        _socket.Send(MemoryMarshal.AsBytes(new ReadOnlySpan<PadRequest>(in _request)));

        int size = _socket.Receive(_message);
        int headSize = Unsafe.SizeOf<PadReply>();
        if (size < headSize || _message[0] != PadLink.Version)
            throw new InvalidDataException(size == 0 ? "It ended" : "It is another version of Controller Magic");

        var reply = MemoryMarshal.Read<PadReply>(_message);
        if (size > headSize)
        {
            _pads = JsonSerializer.Deserialize(_message.AsSpan(headSize, size - headSize), PadLinkJson.Default.PadConnectionArray)
                ?? throw new InvalidDataException("It sent no list of controllers");
        }

        if (reply.State.IsConnected && (uint)reply.ActivePad >= (uint)_pads.Length)
            throw new InvalidDataException($"It uses controller {reply.ActivePad} of {_pads.Length}");
        _reply = reply;
    }

    public void Dispose() => _socket.Dispose();
}
