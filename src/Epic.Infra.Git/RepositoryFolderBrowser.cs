using Epic.Workspace;
namespace Epic.Infra.Git;

/// <summary>
/// Lets the setup view browse checkout folders without granting direct filesystem access.
/// </summary>
/// <remarks>
/// Only local drive paths are browsed. UNC, WebDAV and device paths are rejected before any
/// filesystem call so a client-supplied path can never start an outbound SMB or WebDAV session.
/// </remarks>
public sealed class RepositoryFolderBrowser : IRepositoryFolders
{
    /// <summary>
    /// Bounds one listing so a folder with many children cannot flood the view.
    /// </summary>
    public const int MaximumFolders = 500;

    /// <inheritdoc/>
    public StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    /// <summary>
    /// Lists the immediate child directories of one location on the Epic host.
    /// </summary>
    /// <param name="path">An absolute local directory, or null for the host's current directory.</param>
    /// <param name="cancellationToken">Cancels before and during child enumeration.</param>
    /// <returns>At most <see cref="MaximumFolders"/> immediate child directories; <c>Truncated</c> is true when more exist.</returns>
    /// <exception cref="WorkspaceSetupException">The path is relative, not on a local drive, invalid or unavailable.</exception>
    public RepositoryFolderListing Read(string? path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        path ??= Directory.GetCurrentDirectory();
        var located = RequireLocalFolder(path, "Enter an absolute folder path.", "Enter a folder on a local drive.");

        try
        {
            var location = new DirectoryInfo(located);
            var folders = new List<RepositoryFolder>();
            var truncated = false;
            foreach (DirectoryInfo directory in location.EnumerateDirectories())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (folders.Count == MaximumFolders)
                {
                    truncated = true;
                    break;
                }
                folders.Add(new(directory.Name, directory.FullName));
            }
            return new(location.FullName, location.Parent?.FullName,
                folders.OrderBy(folder => folder.Name, StringComparer.OrdinalIgnoreCase).ToArray(), truncated);
        }
        catch (ArgumentException)
        {
            throw new WorkspaceSetupException("Enter a valid folder path.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new WorkspaceSetupException("Epic could not open that folder. Check the path or choose another folder.");
        }
    }
    /// <inheritdoc/>
    public string NormalizeExistingFolder(string path)
    {
        var normalized = RequireLocalFolder(path, "Select an absolute repository folder.", "Select a repository folder on a local drive.");
        if (!Directory.Exists(normalized))
        {
            throw new WorkspaceSetupException("A selected repository folder is no longer available.");
        }

        return normalized;
    }

    /// <summary>
    /// Normalizes a path and proves it names a local drive before any filesystem access.
    /// </summary>
    /// <param name="path">Caller-supplied path.</param>
    /// <param name="relativeMessage">Message when the path is not fully qualified.</param>
    /// <param name="remoteMessage">Message when the path is a UNC, WebDAV or device path.</param>
    /// <returns>The absolute path without a trailing separator except for a filesystem root.</returns>
    /// <exception cref="WorkspaceSetupException">The path is relative, remote, a device path or syntactically invalid.</exception>
    private static string RequireLocalFolder(string? path, string relativeMessage, string remoteMessage)
    {
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
        {
            throw new WorkspaceSetupException(relativeMessage);
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            throw new WorkspaceSetupException(remoteMessage);
        }

        string normalized;
        try
        {
            normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new WorkspaceSetupException("Enter a valid folder path.");
        }
        if (!IsLocalDriveRoot(Path.GetPathRoot(normalized)))
        {
            throw new WorkspaceSetupException(remoteMessage);
        }

        return normalized;
    }

    // Windows local roots are "X:\"; every other platform has the single root "/".
    private static bool IsLocalDriveRoot(string? root) => OperatingSystem.IsWindows()
        ? root is { Length: 3 } && char.IsAsciiLetter(root[0]) && root[1] == ':' && (root[2] == '\\' || root[2] == '/')
        : root == "/";
}
