namespace ControllerMagic;

// Owned by the thread that acquired it and released on Dispose, so a relaunch started after
// Dispose (Restart) finds the name free instead of quietly exiting as a second instance.
internal sealed class SingleInstanceLock : IDisposable
{
    private static readonly NamedWaitHandleOptions OncePerUser = new() { CurrentUserOnly = true, CurrentSessionOnly = false };

    private readonly Mutex _mutex;

    private SingleInstanceLock(Mutex mutex) => _mutex = mutex;

    public static SingleInstanceLock? TryAcquire(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        // On Linux a plain name counts per terminal session, so a copy started by the desktop and one
        // started in a terminal wouldn't see each other.
        bool createdNew;
        var mutex = OperatingSystem.IsWindows()
            ? new Mutex(initiallyOwned: true, name, out createdNew)
            : new Mutex(initiallyOwned: true, name, OncePerUser, out createdNew);
        if (createdNew)
            return new SingleInstanceLock(mutex);

        mutex.Dispose();
        return null;
    }

    public void Dispose()
    {
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
