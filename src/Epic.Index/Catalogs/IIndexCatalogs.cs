using Epic.Index.Lists;

namespace Epic.Index;

/// <summary>
/// Lets a caller list and create indexes and folders without knowing where the Index data is kept.
/// </summary>
/// <remarks>
/// Every operation is asynchronous, because an implementation may reach the data over a network. An implementation
/// raises the exceptions of this project: <see cref="Epic.Index.Domain.IndexRuleException"/> for input it refuses,
/// <see cref="IndexNotFoundException"/>, <see cref="Epic.Index.Domain.IndexConflictException"/> and
/// <see cref="IndexStorageException"/>.
/// </remarks>
public interface IIndexCatalogs
{
    /// <summary>
    /// Lists the workspaces and indexes available for navigation.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workspaces and indexes the caller may use.</returns>
    Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Lists the workspaces and indexes available for navigation, and reports how far the read has come.
    /// </summary>
    /// <remarks>
    /// A storage that gives the list in one read reports nothing, which is what this default does. A storage that
    /// reads it in pages over a network reports after every page.
    /// </remarks>
    /// <param name="progress">Is told after every page how far the read has come, or <see langword="null"/> when nobody follows it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workspaces and indexes the caller may use.</returns>
    Task<IndexCatalog> CatalogAsync(IProgress<IndexListProgress>? progress, CancellationToken cancellationToken) =>
        CatalogAsync(cancellationToken);

    /// <summary>
    /// Lets a caller through to an index that they may reach: the workspace is one the caller may use, and it holds the index.
    /// </summary>
    /// <remarks>
    /// It is for a caller that needs this answer and nothing that the index holds. This default lists the sources,
    /// which every storage refuses for the same reasons. A storage that can answer without reading them does so.
    /// </remarks>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A task that completes when the caller may reach the index.</returns>
    /// <exception cref="IndexNotFoundException">The caller may not use the workspace, or it holds no index with that key.</exception>
    Task RequireIndexAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        SourcesAsync(workspaceId, shortKey, cancellationToken);

    /// <summary>
    /// Lists source metadata in the selected workspace and index.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The folders and document metadata of the index.</returns>
    Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken);

    /// <summary>
    /// Lists source metadata in the selected workspace and index, and reports how far the read has come.
    /// </summary>
    /// <remarks>
    /// A storage that gives the list in one read reports nothing, which is what this default does. A storage that
    /// reads it in pages over a network reports after every page.
    /// </remarks>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="progress">Is told after every page how far the read has come, or <see langword="null"/> when nobody follows it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The folders and document metadata of the index.</returns>
    Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, IProgress<IndexListProgress>? progress,
        CancellationToken cancellationToken) =>
        SourcesAsync(workspaceId, shortKey, cancellationToken);

    /// <summary>
    /// Creates an index in a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace that will own the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="title">The title of the index.</param>
    /// <param name="description">What the index collects; empty for none.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The new index.</returns>
    Task<IndexEntry> CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a folder in an index.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="name">The name of the folder.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The new folder.</returns>
    Task<IndexFolder> CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken);
}
