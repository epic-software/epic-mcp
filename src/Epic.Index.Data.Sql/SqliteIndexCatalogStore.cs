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
    public IndexCatalog Catalog() =>
        _work.Read<IndexCatalog>(db =>
        {
            // These rows are not read through the catalog, so the operator's workspace limit is applied here.
            IReadOnlyCollection<Guid>? permitted = catalog.Access.Workspaces;
            var result = new IndexCatalog(
                catalog.ListWorkspaces().Select(row => new IndexWorkspace(row.Id, row.Code, row.Name)).ToArray(),
                new IndexStore(db).List(permitted),
                new FolderStore(db).List(permitted),
                new DocumentStore(db).List(permitted));
            return result;
        }, IndexStorageFailures.Translate, CancellationToken.None);

    /// <inheritdoc/>
    /// <remarks>The key is looked up under the writer lock, so two writers cannot both find it unused.</remarks>
    public void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken) =>
        _work.Write<bool>(db =>
        {
            Guid workspace = catalog.RequireWorkspace(index.WorkspaceId);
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
    public Folder CreateFolder(Guid workspaceId, string shortKey, string name) =>
        _work.Write<Folder>(db =>
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId);
            IndexRow index = new IndexStore(db).Find(workspace, shortKey)
                ?? throw new ArgumentException("Choose an index in this workspace.");
            Folder folder = new KnowledgeIndex(workspaceId, shortKey, index.Title, index.Description).CreateFolder(name);
            var folders = new FolderStore(db);
            if (folders.IsNameUsed(workspace, shortKey, folder.Name))
            {
                throw new IndexConflictException("The folder name is already in use in this index.");
            }

            folders.Add(folder, workspace, shortKey);
            return new(folder, HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Read index {shortKey} in workspace {workspaceId} to check for folder {name}."), CancellationToken.None);
}
