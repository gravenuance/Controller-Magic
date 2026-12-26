using System.Runtime.InteropServices;

namespace ControllerMagic;

internal readonly record struct SoundOutput(string Id, string Name);

internal enum CycleDirection
{
    Next,
    Previous,
}

internal interface ISoundOutputs
{
    // Enabled and connected playback devices, in any order.
    IReadOnlyList<SoundOutput> Active();

    // Null when there is no default playback device.
    string? DefaultId();

    void SetDefault(string id);
}

// Steps the default playback device through the connected ones, in name order so the cycle is predictable.
internal sealed class SoundOutputCycler(ISoundOutputs outputs)
{
    // Two quick presses each step from the device the other one chose, not both from the same start.
    private readonly Lock _gate = new();

    // The output now in use, or null when there's none or the system refused the change.
    public SoundOutput? Cycle(CycleDirection direction)
    {
        lock (_gate)
        {
            try
            {
                var active = outputs.Active().OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
                if (active.Count == 0)
                {
                    AppLog.Default.Warning("SoundOutputCycler: no connected sound outputs to switch between");
                    return null;
                }

                string? current = outputs.DefaultId();
                int index = active.FindIndex(o => o.Id == current);
                int step = direction switch
                {
                    CycleDirection.Next => 1,
                    CycleDirection.Previous => -1,
                    _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, null),
                };
                int chosen = index < 0
                    ? (step > 0 ? 0 : active.Count - 1)
                    : (index + step + active.Count) % active.Count;

                var output = active[chosen];
                if (output.Id != current)
                {
                    outputs.SetDefault(output.Id);
                    AppLog.Default.Info($"SoundOutputCycler: switched sound output to '{output.Name}'");
                }

                return output;
            }
            // Interop turns a failing HRESULT into one of these, not always a COMException. Linux throws
            // InvalidOperationException, or ExternalException when pactl is missing.
            catch (Exception ex) when (ex is ExternalException or UnauthorizedAccessException or InvalidCastException or ArgumentException or InvalidOperationException)
            {
                AppLog.Default.Warning($"SoundOutputCycler: couldn't switch sound output (HRESULT 0x{ex.HResult:X8})", ex);
                return null;
            }
        }
    }
}
