using Epic.Workspace;
namespace Epic.Infra.Git;

/// <summary>
/// Lets the setup view browse checkout folders without granting direct filesystem access.
/// </summary>
/// <remarks>
/// Direct UNC, WebDAV and device paths are rejected before filesystem access. Windows drive-letter
/// paths can refer to an operator-mapped drive, and absolute POSIX paths can cross mount points.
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
    /// <param name="path">An absolute host directory, or null for the host's current directory.</param>
    /// <param name="cancellationToken">Cancels before and during child enumeration.</param>
    /// <returns>At most <see cref="MaximumFolders"/> immediate child directories; <c>Truncated</c> is true when more exist.</returns>
    /// <exception cref="WorkspaceSetupException">The path is relative, uses an unsupported root, is invalid or is unavailable.</exception>
    public RepositoryFolderListing Read(string? path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        path ??= Directory.GetCurrentDirectory();
        var located = RequireHostFolder(path, "Enter an absolute folder path.", "Use a host folder path. Direct network and device paths are unsupported.");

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
        var normalized = RequireHostFolder(path, "Select an absolute repository folder.", "Select a host folder. Direct network and device paths are unsupported.");
        if (!Directory.Exists(normalized))
        {
            throw new WorkspaceSetupException("A selected repository folder is no longer available.");
        }

        return normalized;
    }

    /// <summary>
    /// Normalizes a host path and checks its root syntax before filesystem access.
    /// </summary>
    /// <param name="path">Caller-supplied path.</param>
    /// <param name="relativeMessage">Message when the path is not fully qualified.</param>
    /// <param name="remoteMessage">Message when the path is a UNC, WebDAV or device path.</param>
    /// <returns>The absolute path without a trailing separator except for a filesystem root.</returns>
    /// <exception cref="WorkspaceSetupException">The path is relative, remote, a device path or syntactically invalid.</exception>
    private static string RequireHostFolder(string? path, string relativeMessage, string remoteMessage)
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
        if (!IsHostPathRoot(Path.GetPathRoot(normalized)))
        {
            throw new WorkspaceSetupException(remoteMessage);
        }

        return normalized;
    }

    // Windows drive-letter roots are "X:\"; every other platform has the single root "/".
    private static bool IsHostPathRoot(string? root) => OperatingSystem.IsWindows()
        ? root is { Length: 3 } && char.IsAsciiLetter(root[0]) && root[1] == ':' && (root[2] == '\\' || root[2] == '/')
        : root == "/";
}
