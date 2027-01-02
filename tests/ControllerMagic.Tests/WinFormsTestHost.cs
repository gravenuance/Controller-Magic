using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace ControllerMagic.Tests;

// WinForms defaults to catching exceptions thrown inside a WndProc callback (such as SendMessage)
// and showing its own modal "Unhandled exception" dialog on the user's desktop, which hangs the test
// run until dismissed. Setting threadScope: false applies ThrowException to every xUnit worker thread
// so WndProc exceptions fail the test immediately instead of opening a dialog.
internal static class WinFormsTestHost
{
    [ModuleInitializer]
    internal static void ThrowWndProcExceptions() =>
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: false);
}
