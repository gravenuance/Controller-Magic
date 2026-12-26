using Avalonia;
using Avalonia.Headless;
using Xunit;

namespace ControllerMagic.Tests;

// The app without a screen, drawing for real, for tests of its windows. One for the whole run, as
// Avalonia can start only once in a process.
internal static class HeadlessApp
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public static Task Run(Action test) => Session.Dispatch(test, TestContext.Current.CancellationToken);
}
