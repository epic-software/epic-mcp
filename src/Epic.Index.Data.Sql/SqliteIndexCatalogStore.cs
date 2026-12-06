using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Persists index destinations and their folders, and lists them for the workspaces this host may serve.
/// </summary>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves workspaces and publishes the operator's workspace limit.</param>
internal sealed class SqliteIndexCatalogStore(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog) : IIndexCatalogStore
{
    /// <inheritdoc/>
    public IndexCatalog Catalog()
    {
        try
        {
            using IndexDbContext db = factory.CreateDbContext();
            // Index rows are read directly, so apply the workspace limit to their query as well.
            return new IndexCatalog(
                catalog.ListWorkspaces().Select(row => new IndexWorkspace(row.Id, row.Code, row.Name)).ToArray(),
                new IndexStore(db).List(catalog.Access.Workspaces));
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc/>
    public IndexSources Sources(Guid workspaceId, string shortKey)
    {
        try
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId);
            using IndexDbContext db = factory.CreateDbContext();
            using SqliteTransaction transaction = db.BeginDeferredTransaction();
            using IDbContextTransaction? enlistment = db.Database.UseTransaction(transaction);
            if (!new IndexStore(db).Exists(workspace, shortKey))
            {
                throw new ArgumentException("Choose an index in this workspace.");
            }

            var result = new IndexSources(
                new FolderStore(db).List(workspace, shortKey),
                new DocumentStore(db).List(workspace, shortKey));
            transaction.Commit();
            return result;
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc/>
    /// <remarks>The key is looked up under the writer lock, so two writers cannot both find it unused.</remarks>
    public void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using IndexDbContext db = factory.CreateDbContext();
            using IDbContextTransaction transaction = db.Database.BeginTransaction();
            Guid workspace = catalog.RequireWorkspace(index.WorkspaceId);
            var indexes = new IndexStore(db);
            if (indexes.Exists(workspace, index.ShortKey))
            {
                throw new IndexConflictException("An index with that key already exists in this workspace.");
            }

            indexes.Add(index, workspace);
            cancellationToken.ThrowIfCancellationRequested();
            db.SaveChanges();
            transaction.Commit();
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Reads the index row and makes one name lookup, so the writer lock is held for two indexed seeks
    /// however large the index grows. The unique folder name index remains the final guard.
    /// </remarks>
    public Folder CreateFolder(Guid workspaceId, string shortKey, string name)
    {
        try
        {
            using IndexDbContext db = factory.CreateDbContext();
            using IDbContextTransaction transaction = db.Database.BeginTransaction();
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
            db.SaveChanges();
            transaction.Commit();
            return folder;
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }
}
