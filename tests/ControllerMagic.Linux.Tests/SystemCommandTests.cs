using Xunit;

namespace ControllerMagic.Tests;

public class SystemCommandTests
{
    private static string RunScript(string linux, string windows, TimeSpan? timeout = null) => OperatingSystem.IsWindows()
        ? SystemCommand.Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", windows], timeout ?? TimeSpan.FromSeconds(30))
        : SystemCommand.Run("/bin/sh", ["-c", linux], timeout ?? TimeSpan.FromSeconds(30));

    [Fact]
    public void Success_ReturnsWhatItPrinted() =>
        Assert.Equal("done", RunScript("echo done", "echo done").Trim());

    [Fact]
    public void Failure_ThrowsWithWhatItSaid()
    {
        var failure = Assert.Throws<InvalidOperationException>(() => RunScript("echo no such output >&2; exit 1", "echo no such output>&2& exit 1"));

        Assert.EndsWith("failed: no such output", failure.Message, StringComparison.Ordinal);
        Assert.True(SoundFailure.IsExpected(failure));
    }

    [Fact]
    public void NoAnswer_ThrowsAnExpectedFailure()
    {
        var failure = Assert.Throws<InvalidOperationException>(() =>
            RunScript("sleep 3", "ping -n 3 127.0.0.1 >nul", TimeSpan.FromMilliseconds(100)));

        Assert.IsType<TimeoutException>(failure.InnerException);
    }

    [Fact]
    public void MissingProgram_ThrowsAnExpectedFailure() =>
        Assert.Throws<InvalidOperationException>(() =>
            SystemCommand.Run(Path.Combine(AppContext.BaseDirectory, "no-such-program"), [], TimeSpan.FromSeconds(30)));

    [Fact]
    public void UsersLanguage_IsNotUsed() =>
        Assert.Equal("C.UTF-8", RunScript("echo $LC_ALL", "echo %LC_ALL%").Trim());
}
