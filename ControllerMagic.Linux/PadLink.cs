using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ControllerMagic;

// What the app and the pad reader of controller-magic-pad.service send each other: one request and one
// reply per poll tick, each a message of its own. Both ends are the same program, so the structs go as
// they lie in memory; Version catches a running app whose service has been updated.
internal static class PadLink
{
    public const string SocketPath = "/run/controller-magic/pad.sock";
    public const byte Version = 2;

    // The state and the list of controllers, whose names and paths are the only text.
    public const int MaxReplySize = 128 * 1024;

    // How long either end waits for the other before it looks at what else is up.
    public static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(1);
}

internal struct PadRequest
{
    public byte Version;
    public bool HoldsLightbar;
    public byte Red;
    public byte Green;
    public byte Blue;
    public byte PlayerLights;

    // The PadListVersion the app has, so the list is sent only when it changed; 0 for none.
    public int KnownPadList;
}

// Followed by the controllers as JSON when the app has an older list.
internal struct PadReply
{
    public byte Version;
    public bool ReportsStopped;
    public BatteryLevel Battery;
    public int PadListVersion;

    // Which of the controllers is in use, or -1.
    public int ActivePad;

    // 0 for none.
    public ulong BluetoothAddress;
    public PadState State;
}

[JsonSerializable(typeof(PadConnection[]))]
internal sealed partial class PadLinkJson : JsonSerializerContext;

// The reader's end: answers requests with what an IPadReader reads.
internal sealed class PadReplies(IPadReader reader)
{
    private PadConnection[] _pads = [];
    private byte[] _padsJson = Serialize([]);
    private int _padListVersion = 1;

    // Returns the size of the reply. A message that is no request is an InvalidDataException.
    public int Answer(ReadOnlySpan<byte> message, Span<byte> reply)
    {
        if (message.Length != Unsafe.SizeOf<PadRequest>() || message[0] != PadLink.Version)
            throw new InvalidDataException("The program that asked for the controller isn't this version of Controller Magic");

        var request = MemoryMarshal.Read<PadRequest>(message);
        if (request.HoldsLightbar)
            reader.SetLightbar(Color.FromArgb(request.Red, request.Green, request.Blue));
        else
            reader.ReleaseLightbar();

        reader.PumpEvents();
        reader.SetPlayerLights(request.PlayerLights);
        reader.TryGetLatest(out var state);
        TrackPads(reader.Connections);

        MemoryMarshal.Write(reply, new PadReply
        {
            Version = PadLink.Version,
            ReportsStopped = reader.ReportsStopped,
            Battery = reader.Battery,
            PadListVersion = _padListVersion,
            ActivePad = reader.ActiveConnection is { } active ? Array.IndexOf(_pads, active) : -1,
            BluetoothAddress = reader.BluetoothAddress ?? 0,
            State = state,
        });
        int size = Unsafe.SizeOf<PadReply>();
        if (request.KnownPadList == _padListVersion)
            return size;

        _padsJson.CopyTo(reply[size..]);
        return size + _padsJson.Length;
    }

    private void TrackPads(IReadOnlyList<PadConnection> pads)
    {
        if (IsKnown(pads))
            return;

        _pads = [.. pads];
        _padsJson = Serialize(_pads);
        _padListVersion++;
    }

    // Runs every tick, so without LINQ.
    private bool IsKnown(IReadOnlyList<PadConnection> pads)
    {
        if (pads.Count != _pads.Length)
            return false;

        for (int i = 0; i < _pads.Length; i++)
        {
            if (!ReferenceEquals(pads[i], _pads[i]))
                return false;
        }

        return true;
    }

    private static byte[] Serialize(PadConnection[] pads) =>
        JsonSerializer.SerializeToUtf8Bytes(pads, PadLinkJson.Default.PadConnectionArray);
}
