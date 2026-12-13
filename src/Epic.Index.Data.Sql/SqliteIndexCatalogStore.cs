using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Persists index destinations and their folders, and lists them for the workspaces this host may serve.
/// </summary>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves workspaces and publishes the operator's workspace limit.</param>
internal sealed class SqliteIndexCatalogStore(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog) : IIndexCatalogStore
{
    private readonly SqliteUnitOfWork<IndexDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking);

    /// <inheritdoc/>
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) =>
        _work.ReadAsync(async db =>
        {
            // Index rows are read directly, so apply the workspace limit to their query as well.
            IndexWorkspace[] workspaces = catalog.ListWorkspaces(cancellationToken: cancellationToken)
                .Select(row => new IndexWorkspace(row.Id, row.Code, row.Name)).ToArray();
            return new IndexCatalog(workspaces,
                await new IndexStore(db).ListAsync(catalog.Access.Workspaces, cancellationToken).ConfigureAwait(false));
        }, IndexStorageFailures.Translate, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>Finds the workspace and makes one lookup of the index by its key. It reads no folder and no document.</remarks>
    public Task RequireIndexAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        _work.ReadAsync(db => OwnerOfAsync(db, workspaceId, shortKey, cancellationToken), IndexStorageFailures.Translate, cancellationToken);

    /// <inheritdoc/>
    public Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        _work.ReadAsync(async db =>
        {
            Guid workspace = await OwnerOfAsync(db, workspaceId, shortKey, cancellationToken).ConfigureAwait(false);
            var result = new IndexSources(
                await new FolderStore(db).ListAsync(workspace, shortKey, cancellationToken).ConfigureAwait(false),
                await new DocumentStore(db).ListAsync(workspace, shortKey, cancellationToken).ConfigureAwait(false));
            return result;
        }, IndexStorageFailures.Translate, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>The key is looked up under the writer lock, so two writers cannot both find it unused.</remarks>
    public void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken) =>
        _work.Write<bool>(db =>
        {
            Guid workspace = catalog.RequireWorkspace(index.WorkspaceId, cancellationToken);
            var indexes = new IndexStore(db);
            if (indexes.Exists(workspace, index.ShortKey))
            {
                throw new IndexConflictException("An index with that key already exists in this workspace.");
            }

            indexes.Add(index, workspace);
            return new(true, HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Read the catalog to check index {index.ShortKey} in workspace {index.WorkspaceId}."), cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// Reads the index row and makes one name lookup, so the writer lock is held for two indexed seeks
    /// however large the index grows. The unique folder name index remains the final guard.
    /// </remarks>
    public Folder CreateFolder(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
        _work.Write<Folder>(db =>
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId, cancellationToken);
            IndexRow index = new IndexStore(db).Find(workspace, shortKey)
                ?? throw new IndexNotFoundException("Choose an index in this workspace.");
            Folder folder = new KnowledgeIndex(workspaceId, shortKey, index.Title, index.Description).CreateFolder(name);
            var folders = new FolderStore(db);
            if (folders.IsNameUsed(workspace, shortKey, folder.Name))
            {
                throw new IndexConflictException("The folder name is already in use in this index.");
            }

            folders.Add(folder, workspace, shortKey);
            return new(folder, HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Read index {shortKey} in workspace {workspaceId} to check for folder {name}."), cancellationToken);

    // The workspace of an index that this host may serve. Every read of one index passes here first.
    private async Task<Guid> OwnerOfAsync(IndexDbContext db, Guid workspaceId, string shortKey, CancellationToken cancellationToken)
    {
        Guid workspace = catalog.RequireWorkspace(workspaceId, cancellationToken);
        return await new IndexStore(db).ExistsAsync(workspace, shortKey, cancellationToken).ConfigureAwait(false)
            ? workspace
            : throw new IndexNotFoundException("Choose an index in this workspace.");
    }
}
