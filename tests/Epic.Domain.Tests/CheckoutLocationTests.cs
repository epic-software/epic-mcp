using Epic.Workspace.Domain;

namespace Epic.Domain.Tests;

[Property("Requirement", "checkout-location")]
public sealed class CheckoutLocationTests
{
    private static Func<string?, bool> Sut => CheckoutLocation.IsLocal;

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(@"\\server\share\repository")]
    [Arguments("//server/share/repository")]
    [Arguments(@"\\server@SSL\DavWWWRoot\repository")]
    [Arguments(@"\\?\C:\repository")]
    [Arguments(@"\\?\UNC\server\share\repository")]
    [Arguments(@"\\.\pipe\repository")]
    public async Task IsLocal_RemoteDeviceOrMissingPath_ReturnsFalse(string? path)
    {
        // Arrange

        // Act
        var actual = Sut(path);

        // Assert
        await Assert.That(actual).IsFalse();
    }

    [Test]
    [Arguments("repository")]
    [Arguments("checkouts/repository")]
    [Arguments("../repository")]
    public async Task IsLocal_RelativePath_ReturnsTrue(string path)
    {
        // Arrange

        // Act
        var actual = Sut(path);

        // Assert
        await Assert.That(actual).IsTrue();
    }

    [Test]
    public async Task IsLocal_AbsoluteFolderOnThisHost_ReturnsTrue()
    {
        // Arrange
        string path = Path.Combine(Path.GetTempPath(), "repository");

        // Act
        var actual = Path.IsPathFullyQualified(path);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(Sut(path)).IsTrue();
    }

    [Test]
    public async Task IsLocal_WindowsPathForms_AcceptsOnlyDriveLetterRoots()
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), "Drive letters and mixed-separator UNC forms exist only on Windows.");

        // Act
        var actual = Sut(@"C:\repository");

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(Sut("C:/repository")).IsTrue();
        await Assert.That(Sut(@"\/server\share\repository")).IsFalse();
        await Assert.That(Sut(@"/\server\share\repository")).IsFalse();
    }
}
