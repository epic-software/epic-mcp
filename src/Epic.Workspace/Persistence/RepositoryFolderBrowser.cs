using Epic.Workspace;
namespace Epic.Workspace.Persistence;

/// <summary>
/// Lets the setup view browse checkout folders without granting direct filesystem access.
/// </summary>
public sealed class RepositoryFolderBrowser : IRepositoryFolders
{
    /// <inheritdoc/>
    public StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    /// <summary>
    /// Lists the immediate child directories of one location on the Epic host.
    /// </summary>
    public RepositoryFolderListing Read(string? path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        path ??= Directory.GetCurrentDirectory();
        if (!Path.IsPathFullyQualified(path))
            throw new WorkspaceSetupException("Enter an absolute folder path.");

        try
        {
            var location = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
            var folders = new List<RepositoryFolder>();
            foreach (var directory in location.EnumerateDirectories())
            {
                cancellationToken.ThrowIfCancellationRequested();
                folders.Add(new(directory.Name, directory.FullName));
            }
            return new(location.FullName, location.Parent?.FullName,
                folders.OrderBy(folder => folder.Name, StringComparer.OrdinalIgnoreCase).ToArray());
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
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
            throw new WorkspaceSetupException("Select an absolute repository folder.");
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Directory.Exists(normalized)) throw new WorkspaceSetupException("A selected repository folder is no longer available.");
        return normalized;
    }
}

