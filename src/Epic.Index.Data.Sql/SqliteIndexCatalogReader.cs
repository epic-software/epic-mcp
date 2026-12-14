using Epic.Index;
using Epic.Index.Data.EntityFramework.Repositories;
using Epic.Index.Lists;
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
            IndexWorkspace[] workspaces = [.. Workspaces(cancellationToken)];
            // Index rows are read directly, so apply the workspace limit to their query as well.
            return new IndexCatalog(workspaces,
                await IndexRepository.ListAsync(db, catalog.Access.Workspaces, cancellationToken).ConfigureAwait(false));
        }, IndexStorageFailures.Translate, cancellationToken);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<IndexEntry>> IndexesAsync(CatalogIndexKey? after, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        // Index rows are read directly, so apply the workspace limit to their query as well.
        return await _work.ReadAsync(db => IndexRepository.ListAsync(db, catalog.Access.Workspaces, after, count, cancellationToken),
            IndexStorageFailures.Translate, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The workspaces of an installation are few and come from the module of the workspaces, which lists them whole, so
    /// this page is cut from that list in memory. <see cref="Guid.CompareTo(Guid)"/> orders them as SQLite orders the
    /// text it keeps for a workspace identity, which is the order of <see cref="IndexesAsync"/>.
    /// </remarks>
    public Task<IReadOnlyList<IndexWorkspace>> WorkspacesAsync(Guid? after, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return _work.ReadAsync(_ => Task.FromResult<IReadOnlyList<IndexWorkspace>>([.. Workspaces(cancellationToken)
            .Where(workspace => after is not { } last || workspace.Id.CompareTo(last) > 0)
            .OrderBy(static workspace => workspace.Id)
            .Take(count)]), IndexStorageFailures.Translate, cancellationToken);
    }

    // The workspaces this installation may serve; the catalog applies the workspace limit itself.
    private IEnumerable<IndexWorkspace> Workspaces(CancellationToken cancellationToken) =>
        catalog.ListWorkspaces(cancellationToken: cancellationToken).Select(static row => new IndexWorkspace(row.Id, row.Code, row.Name));
}
