using Xunit;

namespace ControllerMagic.Tests;

public class HidHideBridgeTests
{
    // The driver's lists are replaced whole, so losing an entry would undo another program's setup.
    [Fact]
    public void AddMissing_NewEntry_KeepsEveryExistingOneAndAppendsIt() =>
        Assert.Equal(
            ["HID\\OTHER", "HID\\PAD0", "HID\\PAD1"],
            HidHideBridge.AddMissing(["HID\\OTHER", "HID\\PAD0"], ["HID\\PAD1"]));

    [Fact]
    public void AddMissing_EntryThatDiffersOnlyInCase_IsAlreadyThere() =>
        Assert.Equal(["HID\\PAD0"], HidHideBridge.AddMissing(["HID\\PAD0"], ["hid\\pad0"]));

    // An XInput pad can show up under both of its device interfaces.
    [Fact]
    public void AddMissing_SameNewEntryTwice_IsAddedOnce() =>
        Assert.Equal(["HID\\PAD0"], HidHideBridge.AddMissing([], ["HID\\PAD0", "HID\\PAD0"]));
}

public class DeviceTreeTests
{
    private static readonly Guid VolumeInterface = new("53F5630D-B6BF-11D0-94F2-00A0C91EFB8B");

    [Theory]
    [InlineData(@"ROOT\SYSTEM\0001", true)] // ViGEmBus
    [InlineData(@"root\usb\0000", true)]
    [InlineData(@"ACPI\PNP0A08\0", false)]
    [InlineData(@"ROOT\VOLMGR\0000", false)]
    public void IsSoftwareBus_OnlyRootEnumeratedSystemAndUsbDevices(string topmostInstanceId, bool expected) =>
        Assert.Equal(expected, DeviceTree.IsSoftwareBus(topmostInstanceId));

    // Every Windows machine has a volume, so this runs the real lookups anywhere.
    [Fact]
    public void PresentInterfaces_OfVolumes_EachLeadToADevice()
    {
        var interfaces = DeviceTree.PresentInterfaces(VolumeInterface);

        Assert.NotEmpty(interfaces);
        Assert.All(interfaces, path => Assert.StartsWith(@"STORAGE\", DeviceTree.InstanceIdOf(path), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PresentInterfaces_UnknownClass_IsEmpty() =>
        Assert.Empty(DeviceTree.PresentInterfaces(new Guid("00000000-1111-2222-3333-444444444444")));

    [Fact]
    public void InstanceIdOf_PathWindowsDoesNotKnow_IsNull() =>
        Assert.Null(DeviceTree.InstanceIdOf(@"\\?\hid#vid_0000&pid_0000#none#{4d1e55b2-f16f-11cf-88cb-001111000030}"));
}
