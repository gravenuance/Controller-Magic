using Xunit;

namespace ControllerMagic.Tests;

public sealed class LinuxInputDeviceTests : IDisposable
{
    private readonly string _classFolder = Directory.CreateTempSubdirectory("cm-input-").FullName;

    public LinuxInputDeviceTests()
    {
        string device = Path.Combine(_classFolder, "event5", "device");
        Directory.CreateDirectory(device);
        File.WriteAllText(Path.Combine(device, "uniq"), "aa:bb:cc:dd:ee:0f\n");
    }

    public void Dispose() => Directory.Delete(_classFolder, recursive: true);

    [Fact]
    public void UniqueId_IsWhatTheKernelHasForThatDevice() =>
        Assert.Equal("aa:bb:cc:dd:ee:0f", LinuxInputDevice.UniqueId("/dev/input/event5", _classFolder));

    [Theory]
    [InlineData("/dev/input/event6")]
    [InlineData("/dev/hidraw5")]
    [InlineData("event5")]
    [InlineData(null)]
    public void UniqueId_AnyOtherPath_IsNull(string? path) =>
        Assert.Null(LinuxInputDevice.UniqueId(path, _classFolder));

    [Theory]
    [InlineData("11-22-33-44-55-66", "/dev/input/event5", 0x112233445566ul)]
    [InlineData(null, "/dev/input/event5", 0xAABBCCDDEE0Ful)]
    [InlineData(null, "/dev/input/event6", null)]
    public void PadsAddress_IsSdlsOrElseTheKernels(string? serial, string path, ulong? expected) =>
        Assert.Equal(expected, SdlPad.FindBluetoothAddress(serial, path, _classFolder));
}
