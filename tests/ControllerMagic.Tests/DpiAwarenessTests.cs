using System.Diagnostics;
using System.Windows.Forms;
using Xunit;

namespace ControllerMagic.Tests;

public sealed class DpiAwarenessTests
{
    private const string ChildFlag = "CONTROLLERMAGIC_TEST_DPI_CHILD";

    // A process takes its awareness once, so the check runs in a process of its own: this test assembly again,
    // limited to this test.
    [Fact]
    public async Task TheAppsStartup_MakesTheProcessPerMonitorAware()
    {
        if (Environment.GetEnvironmentVariable(ChildFlag) is not null)
        {
            Assert.Equal(HighDpiMode.DpiUnaware, Application.HighDpiMode);
            Program.ConfigureWinForms();
            Assert.Equal(HighDpiMode.PerMonitorV2, Application.HighDpiMode);
            return;
        }

        var start = new ProcessStartInfo(Path.ChangeExtension(typeof(DpiAwarenessTests).Assembly.Location, ".exe"))
        {
            ArgumentList =
            {
                "-method", $"{typeof(DpiAwarenessTests).FullName}.{nameof(TheAppsStartup_MakesTheProcessPerMonitorAware)}",
                "-noColor",
            },
            Environment = { [ChildFlag] = "1" },
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        using var child = Process.Start(start)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(1));
        string output = await child.StandardOutput.ReadToEndAsync(timeout.Token);
        await child.WaitForExitAsync(timeout.Token);

        Assert.True(child.ExitCode == 0 && output.Contains("Total: 1", StringComparison.Ordinal), output);
    }
}
