using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

public class DriverInstallerTests
{
    private static int Exit(InstallerStepResult hidHide) => DriverInstallProtocol.EncodeExitCode(hidHide);

    [Fact]
    public void ToInstallResult_HidHideSucceeded_ReturnsSuccess()
    {
        var result = DriverInstaller.ToInstallResult(DriverKinds.HidHide, Exit(InstallerStepResult.Succeeded));

        Assert.Equal(InstallOutcome.Success, result.Outcome);
    }

    [Fact]
    public void ToInstallResult_HidHideNeedsReboot_ReturnsRebootRequired()
    {
        var result = DriverInstaller.ToInstallResult(DriverKinds.HidHide, Exit(InstallerStepResult.RebootRequired));

        Assert.Equal(InstallOutcome.RebootRequired, result.Outcome);
    }

    [Fact]
    public void ToInstallResult_HidHideFailed_ReturnsInstallFailed()
    {
        var result = DriverInstaller.ToInstallResult(DriverKinds.HidHide, Exit(InstallerStepResult.Failed));

        Assert.Equal(InstallOutcome.InstallFailed, result.Outcome);
    }

    [Fact]
    public void ToInstallResult_HidHideSignatureInvalid_ReturnsSignatureVerificationFailed()
    {
        var result = DriverInstaller.ToInstallResult(DriverKinds.HidHide, Exit(InstallerStepResult.SignatureInvalid));

        Assert.Equal(InstallOutcome.SignatureVerificationFailed, result.Outcome);
    }

    [Fact]
    public void ToInstallResult_RequestedDriverReportedAsNotRequested_ReturnsInstallFailedRatherThanAssumingSuccess()
    {
        var result = DriverInstaller.ToInstallResult(DriverKinds.HidHide, Exit(InstallerStepResult.NotRequested));

        Assert.Equal(InstallOutcome.InstallFailed, result.Outcome);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(ElevatedDriverInstall.FailedExitCode)]
    [InlineData(-532462766)] // An unhandled .NET exception's process exit code.
    public void ToInstallResult_ExitCodeOutsideTheProtocol_ReturnsInstallFailed(int exitCode)
    {
        var result = DriverInstaller.ToInstallResult(DriverKinds.HidHide, exitCode);

        Assert.Equal(InstallOutcome.InstallFailed, result.Outcome);
    }

    [Theory]
    [InlineData(0, (int)InstallerStepResult.Succeeded)]
    [InlineData(3010, (int)InstallerStepResult.RebootRequired)]
    [InlineData(1603, (int)InstallerStepResult.Failed)]
    [InlineData(-1, (int)InstallerStepResult.Failed)]
    public void DriverPackages_StepResultFromExitCode_MapsMsiExitCodes(int exitCode, int expected) =>
        Assert.Equal((InstallerStepResult)expected, DriverPackages.StepResultFromExitCode(exitCode));
}
