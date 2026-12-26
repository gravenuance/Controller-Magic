using System.Runtime.InteropServices;

namespace ControllerMagic.Tests;

internal sealed class FakeSoundOutputs : ISoundOutputs
{
    public List<SoundOutput> Devices { get; } = [];
    public string? Default { get; set; }
    public bool RefuseSet { get; set; }
    public Action<string>? DefaultSet { get; init; }
    public int SetCalls { get; private set; }

    public IReadOnlyList<SoundOutput> Active() => [.. Devices];

    public string? DefaultId() => Default;

    public void SetDefault(string id)
    {
        SetCalls++;
        if (RefuseSet)
            throw Marshal.GetExceptionForHR(unchecked((int)0x80070005))!; // E_ACCESSDENIED
        Default = id;
        DefaultSet?.Invoke(id);
    }
}
