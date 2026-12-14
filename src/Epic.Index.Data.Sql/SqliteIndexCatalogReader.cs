using Epic.Index;
using Epic.Index.Data.EntityFramework.Repositories;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Lists the workspaces and the indexes that this installation may serve.
/// </summary>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves workspaces and publishes the operator's workspace limit.</param>
internal sealed class SqliteIndexCatalogReader(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog) : IIndexCatalogReader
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
                await IndexRepository.ListAsync(db, catalog.Access.Workspaces, cancellationToken).ConfigureAwait(false));
        }, IndexStorageFailures.Translate, cancellationToken);
}
