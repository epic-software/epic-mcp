using System.Diagnostics;
using System.Globalization;
using Epic.Infra.Git;
using Epic.Workspace;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "workspace-setup")]
public sealed class RepositoryFolderBrowserTests
{
    [Theory]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\server\share\folder")]
    [InlineData(@"\\server@80\share")]
    [InlineData(@"\\?\C:\Windows")]
    [InlineData(@"\\.\C:\Windows")]
    [InlineData("//server/share")]
    public void ReadAndNormalize_RemoteOrDevicePath_RejectBeforeAnyFilesystemCall(string path)
    {
        var browser = new RepositoryFolderBrowser();
        var started = Stopwatch.StartNew();

        WorkspaceSetupException read = Assert.Throws<WorkspaceSetupException>(() => browser.Read(path, CancellationToken.None));
        WorkspaceSetupException normalize = Assert.Throws<WorkspaceSetupException>(() => browser.NormalizeExistingFolder(path));

        // A rejection message proves the guard fired; the I/O messages would prove a connection attempt.
        Assert.DoesNotContain("could not open", read.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("no longer available", normalize.Message, StringComparison.Ordinal);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(2), "Rejection must not wait for a network round trip.");
    }

    [Theory]
    [InlineData("relative/folder")]
    [InlineData("")]
    public void ReadAndNormalize_RelativePath_IsRejected(string path)
    {
        var browser = new RepositoryFolderBrowser();

        Assert.Throws<WorkspaceSetupException>(() => browser.Read(path, CancellationToken.None));
        Assert.Throws<WorkspaceSetupException>(() => browser.NormalizeExistingFolder(path));
    }

    [Fact]
    public void Read_LocalFolder_ListsSortedChildrenAndNormalizesSelection()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("epic-browser-");
        try
        {
            root.CreateSubdirectory("beta");
            root.CreateSubdirectory("Alpha");
            var browser = new RepositoryFolderBrowser();

            RepositoryFolderListing listing = browser.Read(root.FullName + Path.DirectorySeparatorChar, CancellationToken.None);

            Assert.Equal(root.FullName, listing.Path);
            Assert.Equal(root.Parent!.FullName, listing.Parent);
            Assert.Equal(new[] { "Alpha", "beta" }, listing.Folders.Select(folder => folder.Name));
            Assert.All(listing.Folders, folder => Assert.True(Path.IsPathFullyQualified(folder.Path)));
            Assert.False(listing.Truncated);
            Assert.Equal(root.FullName, browser.NormalizeExistingFolder(root.FullName + Path.DirectorySeparatorChar));
            Assert.Throws<WorkspaceSetupException>(() => browser.NormalizeExistingFolder(Path.Combine(root.FullName, "missing")));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Read_MoreChildrenThanTheCap_ReturnsTheCapAndReportsTruncation()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("epic-browser-cap-");
        try
        {
            for (var index = 0; index <= RepositoryFolderBrowser.MaximumFolders; index++)
            {
                root.CreateSubdirectory("folder-" + index.ToString("D4", CultureInfo.InvariantCulture));
            }

            RepositoryFolderListing listing = new RepositoryFolderBrowser().Read(root.FullName, CancellationToken.None);

            Assert.Equal(RepositoryFolderBrowser.MaximumFolders, listing.Folders.Length);
            Assert.True(listing.Truncated);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
