using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Opens Workspace operations with their required SQLite connection and transaction policies.
/// </summary>
/// <param name="factory">Creates one context per operation, configured to open the file for reading and writing.</param>
internal sealed class WorkspaceUnitOfWork(IDbContextFactory<WorkspaceDbContext> factory)
{
    // The same value whoever computes it first, so an unsynchronized assignment is safe.
    private string? _readOnlyConnectionString;

    /// <summary>
    /// Reads a committed snapshot without a writer lock, even when the query uses multiple statements.
    /// </summary>
    internal T Read<T>(Func<WorkspaceDbContext, T> read, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using WorkspaceDbContext db = factory.CreateDbContext();
        db.Database.SetConnectionString(_readOnlyConnectionString ??= ReadOnly(db.Database.GetConnectionString()));
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTrackingWithIdentityResolution;
        db.Database.OpenConnection();

        using SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        using IDbContextTransaction? enlistment = db.Database.UseTransaction(transaction);
        T result = read(db);
        transaction.Commit();
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>
    /// Opens an immediate transaction. The caller owns the context and must dispose it; disposal rolls back uncommitted work.
    /// </summary>
    internal WorkspaceDbContext BeginWrite(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WorkspaceDbContext db = factory.CreateDbContext();
        try
        {
            // The SQLite provider starts write transactions in immediate mode by default.
            db.Database.BeginTransaction();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Saves and commits the caller's write, checking cancellation before either step.
    /// </summary>
    internal static void SaveAndCommit(WorkspaceDbContext db, CancellationToken cancellationToken)
    {
        SaveBeforeCommit(db, cancellationToken);
        db.Database.CommitTransaction();
    }

    /// <summary>
    /// Reports a rejected outcome when a lookup fails before a write can begin.
    /// </summary>
    internal T ReadWithStorageOutcome<T>(Func<WorkspaceDbContext, T> read, CancellationToken cancellationToken)
    {
        try
        {
            return Read(read, cancellationToken);
        }
        catch (SqliteException error)
        {
            throw new WorkspaceStorageException(false, error);
        }
    }

    /// <summary>
    /// Distinguishes failures that reject a write from failures that leave its commit unconfirmed.
    /// </summary>
    internal T WriteWithStorageOutcome<T>(Func<WorkspaceDbContext, T> write, CancellationToken cancellationToken)
    {
        bool committing = false;
        try
        {
            using WorkspaceDbContext db = BeginWrite(cancellationToken);
            T result = write(db);
            if (db.ChangeTracker.HasChanges())
            {
                SaveBeforeCommit(db, cancellationToken);
                committing = true;
                db.Database.CommitTransaction();
            }

            return result;
        }
        catch (Exception error) when (error is SqliteException or DbUpdateException { InnerException: SqliteException })
        {
            throw new WorkspaceStorageException(committing, error);
        }
    }

    private static void SaveBeforeCommit(WorkspaceDbContext db, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        db.SaveChanges();
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static string ReadOnly(string? connectionString) =>
        // A pooled read-only handle can close last and leave WAL sidecars after a file handoff.
        new SqliteConnectionStringBuilder(connectionString) { Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
}
