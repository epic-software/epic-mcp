using Epic.Workspace.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "checkout-location")]
public sealed class CheckoutLocationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"\\server\share\repository")]
    [InlineData("//server/share/repository")]
    [InlineData(@"\\server@SSL\DavWWWRoot\repository")]
    [InlineData(@"\\?\C:\repository")]
    [InlineData(@"\\?\UNC\server\share\repository")]
    [InlineData(@"\\.\pipe\repository")]
    public void IsLocal_RemoteDeviceOrMissingPath_ReturnsFalse(string? path)
    {
        Assert.False(CheckoutLocation.IsLocal(path));
    }

    [Theory]
    [InlineData("repository")]
    [InlineData("checkouts/repository")]
    [InlineData("../repository")]
    public void IsLocal_RelativePath_ReturnsTrue(string path)
    {
        Assert.True(CheckoutLocation.IsLocal(path));
    }

    [Fact]
    public void IsLocal_AbsoluteFolderOnThisHost_ReturnsTrue()
    {
        string path = Path.Combine(Path.GetTempPath(), "repository");

        Assert.True(Path.IsPathFullyQualified(path));
        Assert.True(CheckoutLocation.IsLocal(path));
    }

    [Fact]
    public void IsLocal_WindowsPathForms_AcceptsOnlyDriveLetterRoots()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Drive letters and mixed-separator UNC forms exist only on Windows.");

        Assert.True(CheckoutLocation.IsLocal(@"C:\repository"));
        Assert.True(CheckoutLocation.IsLocal("C:/repository"));
        Assert.False(CheckoutLocation.IsLocal(@"\/server\share\repository"));
        Assert.False(CheckoutLocation.IsLocal(@"/\server\share\repository"));
    }
}
