using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Persists index destinations independently of authored content.
/// </summary>
public interface IIndexCatalogStore
{
    /// <summary>
    /// Reads the destinations available for navigation.
    /// </summary>
    IndexCatalog Catalog();

    /// <summary>
    /// Reads a consistent view of folders and uploads within a single index.
    /// </summary>
    IndexSources Sources(Guid workspaceId, string shortKey);

    /// <summary>
    /// Persists an admitted index under a registered workspace.
    /// </summary>
    /// <exception cref="IndexConflictException">The workspace already has an index with that key.</exception>
    void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken);

    /// <summary>
    /// Admits a folder against retained index membership and persists it in the same transaction.
    /// </summary>
    Folder CreateFolder(Guid workspaceId, string shortKey, string name);

}
