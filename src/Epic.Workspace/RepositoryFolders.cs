namespace Epic.Workspace;

/// <summary>
/// Separates host filesystem operations from workspace setup policy.
/// </summary>
public interface IRepositoryFolders
{
    /// <summary>
    /// Preserves the host filesystem path comparison rules.
    /// </summary>
    StringComparer PathComparer { get; }
    /// <summary>
    /// Resolves host path syntax so an existing registration can be identified without a filesystem read.
    /// </summary>
    /// <param name="path">An absolute local folder path.</param>
    /// <returns>The canonical local path.</returns>
    string NormalizeFolderPath(string path);
    /// <summary>
    /// Resolves a selected checkout before registration starts.
    /// </summary>
    /// <param name="path">A fully qualified existing directory path.</param>
    /// <returns>The absolute path without a trailing separator except when required for a filesystem root.</returns>
    /// <exception cref="WorkspaceSetupException">The path is relative or the directory is unavailable.</exception>
    string NormalizeExistingFolder(string path);
    /// <summary>
    /// Reads the child folders that the host permits the user to browse.
    /// </summary>
    /// <param name="path">An absolute directory, or null for the host's current directory.</param>
    /// <param name="cancellationToken">Cancels before and during child enumeration.</param>
    /// <returns>Immediate child directories with absolute selection paths; no recursive search is performed.</returns>
    RepositoryFolderListing Read(string? path, CancellationToken cancellationToken);
}

/// <summary>
/// Provides navigation without requiring the view to interpret platform path syntax.
/// </summary>
/// <param name="Path">Absolute path of the listed folder.</param>
/// <param name="Parent">Absolute path of the parent folder, or null at a filesystem root.</param>
/// <param name="Folders">Immediate child folders in case-insensitive name order.</param>
/// <param name="Truncated">True when the host capped the listing and more child folders exist.</param>
public sealed record RepositoryFolderListing(string Path, string? Parent, RepositoryFolder[] Folders, bool Truncated = false);

/// <summary>
/// Pairs each readable label with its absolute selection path.
/// </summary>
public sealed record RepositoryFolder(string Name, string Path);
