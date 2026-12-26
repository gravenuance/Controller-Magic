namespace ControllerMagic;

internal static class LinuxInputDevice
{
    public const string ClassFolder = "/sys/class/input";

    private const string NodeFolder = "/dev/input/";

    // What the kernel knows a pad by: over Bluetooth its address. SDL only gives that for a pad it reads
    // through hidraw, which Ubuntu keeps from users; this file is open to all. Null for any other path,
    // so for every pad on Windows.
    public static string? UniqueId(string? devicePath, string classFolder)
    {
        if (devicePath?.StartsWith(NodeFolder, StringComparison.Ordinal) != true)
            return null;

        try
        {
            return File.ReadAllText(Path.Combine(classFolder, devicePath[NodeFolder.Length..], "device", "uniq")).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unplugged again already.
            return null;
        }
    }
}
