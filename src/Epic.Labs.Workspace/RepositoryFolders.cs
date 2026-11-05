namespace Epic.Labs.Workspace;

/// <summary>Separates host filesystem operations from workspace setup policy.</summary>
internal interface IRepositoryFolders
{
    /// <summary>Preserves the host filesystem path comparison rules.</summary>
    StringComparer PathComparer { get; }
    /// <summary>Resolves a selected checkout before registration starts.</summary>
    string NormalizeExistingFolder(string path);
    /// <summary>Reads the child folders that the host permits the user to browse.</summary>
    RepositoryFolderListing Read(string? path, CancellationToken cancellationToken);
}

/// <summary>Provides navigation without requiring the view to interpret platform path syntax.</summary>
internal sealed record RepositoryFolderListing(string Path, string? Parent, RepositoryFolder[] Folders);

/// <summary>Pairs each readable label with its absolute selection path.</summary>
internal sealed record RepositoryFolder(string Name, string Path);
