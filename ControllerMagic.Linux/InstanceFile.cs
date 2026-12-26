namespace ControllerMagic;

// Keeps a user from running the app twice, through a lock on a file that the kernel drops however
// the app ends. A named Mutex would do it too, but .NET keeps those in a .dotnet folder in the home folder.
internal sealed class InstanceFile : IDisposable
{
    // How .NET reports a file another process has locked: Linux's EWOULDBLOCK, and Windows' sharing
    // violation, where only the tests run. Any other failure mustn't pass for a second copy.
    private const int LockedOnLinux = 11;
    private const int LockedOnWindows = unchecked((int)0x80070020);

    private readonly FileStream _file;

    private InstanceFile(FileStream file) => _file = file;

    // Null while another copy holds it. The file itself stays: deleting it could let two copies
    // each lock their own.
    public static InstanceFile? TryAcquire(string folder)
    {
        Directory.CreateDirectory(folder);
        try
        {
            return new InstanceFile(new FileStream(
                Path.Combine(folder, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException ex) when (ex.HResult is LockedOnLinux or LockedOnWindows)
        {
            return null;
        }
    }

    public void Dispose() => _file.Dispose();
}
