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
    public async Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using IndexDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            // Index rows are read directly, so apply the workspace limit to their query as well.
            IndexWorkspace[] workspaces = catalog.ListWorkspaces(cancellationToken: cancellationToken)
                .Select(row => new IndexWorkspace(row.Id, row.Code, row.Name)).ToArray();
            return new IndexCatalog(workspaces,
                await new IndexStore(db).ListAsync(catalog.Access.Workspaces, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc/>
    public async Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken)
    {
        try
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId, cancellationToken);
            await using IndexDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using SqliteTransaction transaction = await db.BeginDeferredTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using IDbContextTransaction? enlistment = await db.Database.UseTransactionAsync(transaction, cancellationToken).ConfigureAwait(false);
            if (!await new IndexStore(db).ExistsAsync(workspace, shortKey, cancellationToken).ConfigureAwait(false))
            {
                throw new ArgumentException("Choose an index in this workspace.");
            }

            var result = new IndexSources(
                await new FolderStore(db).ListAsync(workspace, shortKey, cancellationToken).ConfigureAwait(false),
                await new DocumentStore(db).ListAsync(workspace, shortKey, cancellationToken).ConfigureAwait(false));
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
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
            Guid workspace = catalog.RequireWorkspace(index.WorkspaceId, cancellationToken);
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
