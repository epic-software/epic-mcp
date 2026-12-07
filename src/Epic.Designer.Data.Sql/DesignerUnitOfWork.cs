using System.Text.Json;
using Epic.Designer.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Holds one SQLite snapshot or immediate write transaction for a single application operation.
/// </summary>
/// <remarks>
/// A duplicate is logged here because its conflict exception drops the rejected key or index. Other
/// storage failures retain their cause for the caller's diagnostic boundary.
/// </remarks>
/// <param name="factory">Creates one context per operation.</param>
/// <param name="logger">Receives duplicate constraint failures, or null to log nothing.</param>
internal sealed class DesignerUnitOfWork(IDbContextFactory<DesignerDbContext> factory, ILogger<DesignerUnitOfWork>? logger = null)
{
    // The extended result codes of a rejected primary key and a rejected unique index.
    private const int SqliteConstraintPrimaryKey = 1555;
    private const int SqliteConstraintUnique = 2067;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    /// <summary>
    /// Reads in a read-only snapshot.
    /// </summary>
    internal T Read<T>(Func<DesignerDbContext, T> read, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using DesignerDbContext db = factory.CreateDbContext();
        try
        {
            var connection = new SqliteConnectionStringBuilder(db.Database.GetConnectionString())
            {
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            };
            db.Database.SetConnectionString(connection.ToString());
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
            db.Database.OpenConnection();
            using SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
            using IDbContextTransaction? enlistment = db.Database.UseTransaction(transaction);
            T response = read(db);
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return response;
        }
        catch (Exception error) when (error is SqliteException or JsonException)
        {
            throw Unavailable(error);
        }
    }

    /// <summary>
    /// Runs the edit under an immediate transaction and commits its result.
    /// </summary>
    internal T Write<T>(Func<DesignerDbContext, T> write, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using DesignerDbContext db = factory.CreateDbContext();
        bool committing = false;
        try
        {
            using IDbContextTransaction transaction = db.Database.BeginTransaction();
            T response = write(db);
            cancellationToken.ThrowIfCancellationRequested();
            db.SaveChanges();
            cancellationToken.ThrowIfCancellationRequested();
            committing = true;
            transaction.Commit();
            return response;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DesignerConflictException("The model changed. Reload it before editing.");
        }
        catch (DbUpdateException error) when (IsDuplicate(error))
        {
            DesignerStorageLog.Duplicate(_logger, error);
            throw new DesignerConflictException("The Designer record conflicts with retained data.");
        }
        catch (SqliteException error) when (committing)
        {
            throw new DesignerStorageException("The Designer commit could not be confirmed. Read the stored state before retrying.", true, error);
        }
        catch (Exception error) when (error is SqliteException || error is DbUpdateException { InnerException: SqliteException })
        {
            throw Unavailable(error);
        }
    }

    // Only a duplicate key or name is a conflict with retained data. Any other rejected constraint is a fault.
    private static bool IsDuplicate(DbUpdateException error) => error.InnerException is SqliteException
    {
        SqliteExtendedErrorCode: SqliteConstraintPrimaryKey or SqliteConstraintUnique
    };

    private static DesignerStorageException Unavailable(Exception cause) =>
        new("Designer storage is temporarily unavailable.", false, cause);
}

/// <summary>
/// Holds the log entries of a failed Designer storage operation.
/// </summary>
internal static partial class DesignerStorageLog
{
    /// <summary>
    /// Logs the rejected key or index behind a conflict with retained data.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Information, Message = "A Designer write was rejected as a duplicate of retained data.")]
    internal static partial void Duplicate(ILogger logger, Exception error);
}
