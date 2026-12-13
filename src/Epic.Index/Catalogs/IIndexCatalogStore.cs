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
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workspaces and indexes this host may serve.</returns>
    Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Lets a read through to an index that this host may serve, without reading what the index holds.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A task that completes when the index is there.</returns>
    /// <exception cref="IndexNotFoundException">
    /// The workspace is unknown or outside the operator's limit, or it has no index with that key. The failure is the
    /// one of <see cref="SourcesAsync"/>.
    /// </exception>
    Task RequireIndexAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a consistent view of folders and uploads within a single index.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The folders and document metadata of the index.</returns>
    Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken);

    /// <summary>
    /// Persists an admitted index under a registered workspace.
    /// </summary>
    /// <exception cref="IndexConflictException">The workspace already has an index with that key.</exception>
    void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken);

    /// <summary>
    /// Admits a folder against retained index membership and persists it in the same transaction.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="name">The name of the folder.</param>
    /// <param name="cancellationToken">Cancels the write before it commits, also while it waits for the writer lock.</param>
    /// <returns>The stored folder.</returns>
    Folder CreateFolder(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken);

}
