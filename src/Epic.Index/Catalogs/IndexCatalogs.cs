using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Admits catalog metadata without depending on uploads or dossier persistence.
/// </summary>
/// <remarks>
/// The rules of an index and of a folder are applied here, on what the storage retains. The storage decides nothing:
/// it answers the queries of one unit of work and keeps what the unit stages.
/// </remarks>
/// <param name="work">Runs each read and each write as one unit on the storage.</param>
/// <param name="catalog">Reads the workspaces and the indexes that this installation may serve.</param>
/// <param name="actor">Names the account that makes the writes, or is omitted when the host knows none.</param>
public sealed class IndexCatalogs(IIndexUnitOfWork work, IIndexCatalogReader catalog, IIndexActor? actor = null)
    : IIndexCatalogs, IIndexAccess
{
    /// <summary>
    /// Lists the workspaces and indexes available for navigation.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workspaces and indexes this host may serve.</returns>
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) => catalog.CatalogAsync(cancellationToken);

    /// <summary>
    /// Lets a caller through to an index that this host may serve, without reading what the index holds.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A task that completes when the index is there.</returns>
    /// <remarks>Finds the workspace and makes one lookup of the index by its key. It reads no folder and no document.</remarks>
    public Task RequireIndexAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        work.ReadAsync(ScopeOf(workspaceId), session => RequireAsync(session, shortKey, cancellationToken), cancellationToken);

    /// <summary>
    /// Lists source metadata in the selected workspace and index.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The folders and document metadata of the index.</returns>
    public Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        work.ReadAsync(ScopeOf(workspaceId), async session =>
        {
            IndexEntry index = await RequireAsync(session, shortKey, cancellationToken).ConfigureAwait(false);
            return new IndexSources(
                await session.Folders.ListAsync(index.ShortKey, cancellationToken).ConfigureAwait(false),
                await session.Documents.ListAsync(index.ShortKey, cancellationToken).ConfigureAwait(false));
        }, cancellationToken);

    /// <summary>
    /// Admits the index metadata before storing it.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="title">The title of the index.</param>
    /// <param name="description">The description of the index.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The new index.</returns>
    /// <exception cref="IndexRuleException">A value breaks a rule of an index.</exception>
    /// <exception cref="IndexConflictException">The workspace already has an index under the key.</exception>
    /// <remarks>The key is looked up inside the write, so two writers cannot both find it unused.</remarks>
    public async Task<IndexEntry> CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description,
        CancellationToken cancellationToken)
    {
        var index = KnowledgeIndex.Create(workspaceId, shortKey, title, description);
        return await work.WriteAsync<IndexEntry>(ScopeOf(workspaceId),
            $"The Index commit could not be confirmed. Read the catalog to check index {index.ShortKey} in workspace {index.WorkspaceId}.",
            async session =>
            {
                if (await session.Indexes.FindAsync(index.ShortKey, cancellationToken).ConfigureAwait(false) is not null)
                {
                    throw new IndexConflictException("An index with that key already exists in this workspace.");
                }

                session.Indexes.Add(index);
                return new(new(workspaceId, index.ShortKey, index.Title, index.Description), HasWrite: true);
            }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates the index and folder names before storing the folder.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="name">The name of the folder.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The new folder.</returns>
    /// <exception cref="IndexNotFoundException">The workspace has no index under the key.</exception>
    /// <exception cref="IndexRuleException">The name breaks a rule of a folder.</exception>
    /// <exception cref="IndexConflictException">The index already has a folder of that name, compared without case.</exception>
    /// <remarks>
    /// Reads the index and makes one lookup of the name, so the write holds its turn for two lookups however large
    /// the index grows.
    /// </remarks>
    public Task<IndexFolder> CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
        work.WriteAsync<IndexFolder>(ScopeOf(workspaceId),
            $"The Index commit could not be confirmed. Read index {shortKey} in workspace {workspaceId} to check for folder {name}.",
            async session =>
            {
                IndexEntry index = await RequireAsync(session, shortKey, cancellationToken).ConfigureAwait(false);
                var folder = Folder.Admit(name);
                if (await session.Folders.FindAsync(index.ShortKey, folder.Name, cancellationToken).ConfigureAwait(false) is not null)
                {
                    throw new IndexConflictException(KnowledgeIndex.FolderNameInUse);
                }

                session.Folders.Add(index.ShortKey, folder);
                return new(new(folder.Id, workspaceId, index.ShortKey, folder.Name), HasWrite: true);
            }, cancellationToken);

    /// <summary>
    /// Finds an index of the workspace of a unit, or refuses a key that the workspace does not have.
    /// </summary>
    /// <param name="session">The unit that reads.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The index as it is retained.</returns>
    /// <exception cref="IndexNotFoundException">The workspace has no index under the key.</exception>
    internal static async Task<IndexEntry> RequireAsync(IIndexSession session, string shortKey, CancellationToken cancellationToken) =>
        await session.Indexes.FindAsync(shortKey, cancellationToken).ConfigureAwait(false)
        ?? throw new IndexNotFoundException(IndexFailures.IndexUnavailable);

    // The scope of a unit of work: the workspace, and the account on whose behalf it writes.
    private IndexScope ScopeOf(Guid workspaceId) => new(workspaceId, actor?.Current);
}
