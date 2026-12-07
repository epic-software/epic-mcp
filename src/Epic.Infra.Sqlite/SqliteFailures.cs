using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Identifies provider failures so adapters can apply their storage contracts.
/// </summary>
public static class SqliteFailures
{
    /// <summary>
    /// Identifies a stale EF version or guarded update.
    /// </summary>
    public static bool IsConcurrencyConflict(Exception error) => error is DbUpdateConcurrencyException;

    /// <summary>
    /// Identifies a rejected primary key or unique index by SQLite's extended result code.
    /// </summary>
    public static bool IsUniqueConstraint(Exception error) =>
        (error is DbUpdateException ? error.InnerException : error) is SqliteException { SqliteExtendedErrorCode: 1555 or 2067 };

    /// <summary>
    /// Identifies provider and decoded-row failures.
    /// </summary>
    public static bool IsStorageFailure(Exception error) =>
        error is SqliteException or DbUpdateException or IOException or InvalidDataException;

    /// <summary>
    /// Identifies a storage fault from a commit call.
    /// </summary>
    public static bool IsCommitFailure(Exception error) => error is SqliteException or DbUpdateException or IOException;
}
