using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Admits catalog metadata without depending on uploads or dossier persistence.
/// </summary>
/// <remarks>
/// The writes are synchronous, as the store behind them is. Through <see cref="IIndexCatalogs"/> they are offered as
/// completed tasks, so a caller of the interface needs no knowledge of that.
/// </remarks>
public sealed class IndexCatalogs(IIndexCatalogStore store) : IIndexCatalogs, IIndexAccess
{
    /// <summary>
    /// Lists the workspaces and indexes available for navigation.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workspaces and indexes this host may serve.</returns>
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) => store.CatalogAsync(cancellationToken);

    /// <summary>
    /// Lets a caller through to an index that this host may serve, without reading what the index holds.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A task that completes when the index is there.</returns>
    public Task RequireIndexAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        store.RequireIndexAsync(workspaceId, shortKey, cancellationToken);

    /// <summary>
    /// Lists source metadata in the selected workspace and index.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The folders and document metadata of the index.</returns>
    public Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        store.SourcesAsync(workspaceId, shortKey, cancellationToken);

    /// <summary>
    /// Admits the index metadata before storing it.
    /// </summary>
    public IndexEntry CreateIndex(Guid workspaceId, string shortKey, string title, string description, CancellationToken cancellationToken)
    {
        var index = KnowledgeIndex.Create(workspaceId, shortKey, title, description);
        store.CreateIndex(index, cancellationToken);
        return new(workspaceId, index.ShortKey, index.Title, index.Description);
    }

    /// <summary>
    /// Validates the index and folder names before storing the folder.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="name">The name of the folder.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The new folder.</returns>
    public IndexFolder CreateFolder(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken)
    {
        Folder folder = store.CreateFolder(workspaceId, shortKey, name, cancellationToken);
        return new(folder.Id, workspaceId, shortKey, folder.Name);
    }

    /// <inheritdoc/>
    Task<IndexEntry> IIndexCatalogs.CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description,
        CancellationToken cancellationToken) =>
        SynchronousWork.CompleteAsync(() => CreateIndex(workspaceId, shortKey, title, description, cancellationToken));

    /// <inheritdoc/>
    Task<IndexFolder> IIndexCatalogs.CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
        SynchronousWork.CompleteAsync(() => CreateFolder(workspaceId, shortKey, name, cancellationToken));
}
