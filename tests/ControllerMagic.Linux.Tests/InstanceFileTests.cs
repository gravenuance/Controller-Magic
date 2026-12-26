using Xunit;

namespace ControllerMagic.Tests;

public sealed class InstanceFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("cm-instance-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void TryAcquire_IsNullUntilTheHolderIsDone()
    {
        string folder = Path.Combine(_dir, "made", "when", "missing");
        using (var first = InstanceFile.TryAcquire(folder))
        {
            Assert.NotNull(first);
            Assert.Null(InstanceFile.TryAcquire(folder));
        }

        using var relaunched = InstanceFile.TryAcquire(folder);
        Assert.NotNull(relaunched);
    }

    // Otherwise a real fault would look like the app quietly not starting.
    [Fact]
    public void TryAcquire_FolderCantBeMade_Throws()
    {
        string file = Path.Combine(_dir, "file");
        File.WriteAllText(file, "");

        Assert.ThrowsAny<IOException>(() => InstanceFile.TryAcquire(Path.Combine(file, "folder")));
    }
}
