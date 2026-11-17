using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Runs every Workspace storage operation with its own context and one transaction rule.
/// </summary>
/// <remarks>
/// An operation gets a <see cref="WorkspaceSession"/>, whose stores share the context. The context itself is
/// not handed out. A read opens the file read-only and uses a deferred transaction, so one operation reads
/// one committed state without taking the writer lock, and it does not track what it loads. A write takes
/// the SQLite writer lock before it reads, so a lookup and the insert it guards cannot be separated by
/// another writer. The operations are synchronous, like the ports of this module: SQLite has no
/// asynchronous I/O. Failures of the provider and of a save leave unchanged; this module has no storage
/// exception of its own yet. There is no retry for a busy database. Instances hold no state besides the
/// factory and the read-only form of its connection string, and are safe for concurrent calls.
/// </remarks>
/// <param name="factory">Creates one context per operation, configured to open the file for reading and writing.</param>
internal sealed class WorkspaceUnitOfWork(IDbContextFactory<WorkspaceDbContext> factory)
{
    // The same value whoever computes it first, so an unsynchronized assignment is safe.
    private string? _readOnlyConnectionString;

    /// <summary>
    /// Reads from one committed state.
    /// </summary>
    /// <typeparam name="T">The result of the read.</typeparam>
    /// <param name="read">The queries of the operation, through the stores of its session.</param>
    /// <param name="cancellationToken">Cancels before the read starts and before its result is returned.</param>
    /// <returns>The result of the read.</returns>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    internal T Read<T>(Func<WorkspaceSession, T> read, CancellationToken cancellationToken)
    {
        T result = Run(
            db =>
            {
                // Nothing a read loads is saved, so nothing is tracked. Identity resolution still gives one instance per row.
                db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTrackingWithIdentityResolution;
                return read(new WorkspaceSession(db));
            },
            deferred: true,
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>
    /// Reads and stages rows under the writer lock, then saves and commits when the operation returns.
    /// </summary>
    /// <typeparam name="T">The result of the operation.</typeparam>
    /// <param name="write">Checks retained state and stages rows through the stores of its session.</param>
    /// <param name="cancellationToken">Cancels before the lock is taken, before the save and before the commit; nothing is committed then.</param>
    /// <returns>The result of the operation, after the commit.</returns>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    /// <exception cref="DbUpdateException">A key, a unique index or a foreign key rejected a staged row. Nothing is committed.</exception>
    internal T Write<T>(Func<WorkspaceSession, T> write, CancellationToken cancellationToken) => Run(
        db =>
        {
            T result = write(new WorkspaceSession(db));
            cancellationToken.ThrowIfCancellationRequested();
            db.SaveChanges();
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        },
        deferred: false,
        cancellationToken);

    /// <summary>
    /// Stages rows under the writer lock, then saves and commits when the operation returns.
    /// </summary>
    /// <param name="write">Checks retained state and stages rows through the stores of its session.</param>
    /// <param name="cancellationToken">Cancels before the lock is taken, before the save and before the commit; nothing is committed then.</param>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    /// <exception cref="DbUpdateException">A key, a unique index or a foreign key rejected a staged row. Nothing is committed.</exception>
    internal void Write(Action<WorkspaceSession> write, CancellationToken cancellationToken) => Write(
        session =>
        {
            write(session);
            // The operation has no result. C# has no type for that, so the shared path gets a value nobody reads.
            return true;
        },
        cancellationToken);

    private T Run<T>(Func<WorkspaceDbContext, T> operation, bool deferred, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using WorkspaceDbContext db = factory.CreateDbContext();
        if (deferred)
        {
            // A read-only connection cannot change the file. It is also faster than a read-write one for the
            // same read while no other connection is open, which is the normal case for a single host.
            db.Database.SetConnectionString(_readOnlyConnectionString ??= ReadOnly(db.Database.GetConnectionString()));
        }

        db.Database.OpenConnection();
        // EF Core cannot choose the SQLite lock mode, so the provider connection begins the transaction.
        using SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred);
        using IDbContextTransaction? enlistment = db.Database.UseTransaction(transaction);
        T result = operation(db);
        transaction.Commit();
        return result;
    }

    private static string ReadOnly(string? connectionString) =>
        new SqliteConnectionStringBuilder(connectionString) { Mode = SqliteOpenMode.ReadOnly }.ToString();
}
