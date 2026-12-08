using Epic.Workspace.Domain;

namespace Epic.Domain.Tests;

[Property("Requirement", "workspace-domain")]
public sealed class CheckoutPlacementTests
{
    // The rule reads only the text, so the drive does not have to exist.
    private static string Local => OperatingSystem.IsWindows() ? @"C:\elsewhere\billing" : "/elsewhere/billing";

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments(@"\\server\share\billing")]
    [Arguments("//server/share/billing")]
    [Arguments(@"\\server@SSL\DavWWWRoot\billing")]
    [Arguments(@"\\?\C:\billing")]
    [Arguments(@"\\.\pipe\billing")]
    public async Task External_BlankRemoteOrDevicePath_IsRefused(string? path)
    {
        // Arrange

        // Act
        Func<CheckoutPlacement> act = () => CheckoutPlacement.External(path!);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
    }

    [Test]
    public async Task External_LocalPath_KeepsThePathAsGiven()
    {
        // Arrange

        // Act
        var actual = CheckoutPlacement.External(Local);

        // Assert
        await Assert.That(actual.IsManaged).IsFalse();
        await Assert.That(actual.ExternalPath).IsEqualTo(Local);
        await Assert.That(actual).IsEqualTo(CheckoutPlacement.External(Local));
        await Assert.That(actual).IsNotEqualTo(CheckoutPlacement.Managed);
    }

    [Test]
    public async Task Managed_HasNoPathOfItsOwn()
    {
        // Arrange

        // Act
        CheckoutPlacement actual = CheckoutPlacement.Managed;

        // Assert
        await Assert.That(actual.IsManaged).IsTrue();
        await Assert.That(actual.ExternalPath).IsNull();
    }
}
