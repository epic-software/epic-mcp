using Epic.Index;
using Epic.Index.Data.EntityFramework.Repositories;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Runs the units of work of the Index use cases on the SQLite database of an installation.
/// </summary>
/// <remarks>
/// A read sees one snapshot. A write holds the writer lock of the database file from its first query to its commit,
/// so it is alone among all writes, which is more than the port asks. The workspace of a unit is looked up before
/// its first query: a workspace this installation does not serve is not found.
/// </remarks>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves the workspaces this host may serve.</param>
internal sealed class SqliteIndexUnitOfWork(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog) : IIndexUnitOfWork
{
    private readonly SqliteUnitOfWork<IndexDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking);

    /// <inheritdoc/>
    public Task<T> ReadAsync<T>(IndexScope scope, Func<IIndexReadSession, Task<T>> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        return _work.ReadAsync(db => read(new IndexSession(db, catalog.RequireWorkspace(scope.WorkspaceId, cancellationToken), scope.Actor)),
            IndexStorageFailures.Translate, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<T> WriteAsync<T>(IndexScope scope, string unconfirmed, Func<IIndexSession, Task<IndexWrite<T>>> write,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        return _work.WriteAsync(async db =>
        {
            IndexWrite<T> result = await write(new IndexSession(db, catalog.RequireWorkspace(scope.WorkspaceId, cancellationToken), scope.Actor))
                .ConfigureAwait(false);
            return new SqliteWrite<T>(result.Value, result.HasWrite);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase, unconfirmed), cancellationToken);
    }
}
