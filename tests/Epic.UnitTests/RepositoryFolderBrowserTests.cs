using System.Diagnostics;
using System.Globalization;
using Epic.Infra.Git;
using Epic.Workspace;

namespace Epic.UnitTests;

[Property("Requirement", "workspace-setup")]
public sealed class RepositoryFolderBrowserTests
{
    private RepositoryFolderBrowser Sut { get; } = new RepositoryFolderBrowser();

    [Test]
    [Arguments(@"\\server\share")]
    [Arguments(@"\\server\share\folder")]
    [Arguments(@"\\server@80\share")]
    [Arguments(@"\\?\C:\Windows")]
    [Arguments(@"\\.\C:\Windows")]
    [Arguments("//server/share")]
    public async Task ReadAndNormalize_RemoteOrDevicePath_RejectBeforeAnyFilesystemCall(string path)
    {
        // Arrange
        RepositoryFolderBrowser browser = Sut;
        var started = Stopwatch.StartNew();

        // Act
        Func<RepositoryFolderListing> act = () => browser.Read(path, CancellationToken.None);

        // Assert
        WorkspaceSetupException read = (await Assert.That(act).ThrowsExactly<WorkspaceSetupException>())!;
        WorkspaceSetupException normalize = (await Assert.That(() => browser.NormalizeExistingFolder(path)).ThrowsExactly<WorkspaceSetupException>())!;

        // A rejection message proves the guard fired; the I/O messages would prove a connection attempt.
        await Assert.That(read.Message).DoesNotContain("could not open", StringComparison.Ordinal);
        await Assert.That(normalize.Message).DoesNotContain("no longer available", StringComparison.Ordinal);
        await Assert.That(started.Elapsed < TimeSpan.FromSeconds(2)).IsTrue().Because("Rejection must not wait for a network round trip.");
    }

    [Test]
    [Arguments("relative/folder")]
    [Arguments("")]
    public async Task ReadAndNormalize_RelativePath_IsRejected(string path)
    {
        // Arrange
        RepositoryFolderBrowser browser = Sut;

        // Act
        Func<RepositoryFolderListing> act = () => browser.Read(path, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(() => browser.NormalizeExistingFolder(path)).ThrowsExactly<WorkspaceSetupException>();
    }

    [Test]
    public async Task Read_LocalFolder_ListsSortedChildrenAndNormalizesSelection()
    {
        // Arrange

        // Act
        DirectoryInfo root = Directory.CreateTempSubdirectory("epic-browser-");

        // Assert
        try
        {
            root.CreateSubdirectory("beta");
            root.CreateSubdirectory("Alpha");
            RepositoryFolderBrowser browser = Sut;

            RepositoryFolderListing listing = browser.Read(root.FullName + Path.DirectorySeparatorChar, CancellationToken.None);

            await Assert.That(listing.Path).IsEqualTo(root.FullName);
            await Assert.That(listing.Parent).IsEqualTo(root.Parent!.FullName);
            await Assert.That(listing.Folders.Select(folder => folder.Name)).IsEquivalentTo(new[] { "Alpha", "beta" }, CollectionOrdering.Matching);
            foreach (RepositoryFolder folder in listing.Folders)
            {
                await Assert.That(Path.IsPathFullyQualified(folder.Path)).IsTrue();
            }
            await Assert.That(listing.Truncated).IsFalse();
            await Assert.That(browser.NormalizeExistingFolder(root.FullName + Path.DirectorySeparatorChar)).IsEqualTo(root.FullName);
            await Assert.That(() => browser.NormalizeExistingFolder(Path.Combine(root.FullName, "missing"))).ThrowsExactly<WorkspaceSetupException>();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Test]
    public async Task Read_MoreChildrenThanTheCap_ReturnsTheCapAndReportsTruncation()
    {
        // Arrange

        // Act
        DirectoryInfo root = Directory.CreateTempSubdirectory("epic-browser-cap-");

        // Assert
        try
        {
            for (var index = 0; index <= RepositoryFolderBrowser.MaximumFolders; index++)
            {
                root.CreateSubdirectory("folder-" + index.ToString("D4", CultureInfo.InvariantCulture));
            }

            RepositoryFolderListing listing = Sut.Read(root.FullName, CancellationToken.None);

            await Assert.That(listing.Folders.Length).IsEqualTo(RepositoryFolderBrowser.MaximumFolders);
            await Assert.That(listing.Truncated).IsTrue();
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
