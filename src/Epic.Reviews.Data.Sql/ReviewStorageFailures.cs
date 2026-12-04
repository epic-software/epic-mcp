using System.Text.Json;
using Epic.Reviews.Contracts;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Holds the one failure policy of the Reviews store.
/// </summary>
/// <remarks>
/// A provider fault, a damaged row and a failed integrity check become <see cref="ReviewStorageException"/> with
/// <see cref="ReviewStorageFailure.Unavailable"/>. A lost optimistic update becomes
/// <see cref="ReviewConflictException"/>. The policy decides by exception type alone. So an
/// <see cref="InvalidDataException"/>, <see cref="IOException"/> or <see cref="JsonException"/> that a
/// programming error throws inside an operation is reported as a storage failure as well. Every other
/// type is left alone: business exceptions, cancellation and argument or state errors pass through
/// unchanged. The functions are pure and safe from any thread.
/// </remarks>
internal static class ReviewStorageFailures
{
    private const string UnavailableMessage = "The review store is unavailable or contains invalid data.";
    private const string ConflictMessage = "The review was changed by another writer. Reload it and try again.";

    // SQLite extended result codes for a row whose primary key or unique key already exists.
    private const int SqliteConstraintPrimaryKey = 1555;
    private const int SqliteConstraintUnique = 2067;

    /// <summary>
    /// Translates a failure of a storage operation that did not reach its commit.
    /// </summary>
    /// <param name="error">The failure.</param>
    /// <returns>The exception to throw instead, or null when the failure is not a storage failure.</returns>
    internal static Exception? Translate(Exception error) => error switch
    {
        DbUpdateConcurrencyException => new ReviewConflictException(ConflictMessage, error),
        SqliteException or DbUpdateException or IOException or InvalidDataException or JsonException
            or WorkspaceStorageException { OutcomeUnknown: false } =>
            new ReviewStorageException(ReviewStorageFailure.Unavailable, UnavailableMessage, error),
        _ => null
    };

    /// <summary>
    /// Translates a failure of a save that ran without the writer lock.
    /// </summary>
    /// <param name="error">The failure.</param>
    /// <returns>The exception to throw instead, or null when the failure is not a storage failure.</returns>
    /// <remarks>
    /// Without the lock, a row that another writer inserted between the read and the save shows up as a key
    /// collision. That is the same lost race as a stale row version, so it is reported as a conflict. Under the
    /// writer lock a key collision cannot be a race and stays a storage failure.
    /// </remarks>
    internal static Exception? TranslateOptimistic(Exception error) =>
        error is DbUpdateException { InnerException: SqliteException { SqliteExtendedErrorCode: SqliteConstraintPrimaryKey or SqliteConstraintUnique } }
            ? new ReviewConflictException(ConflictMessage, error)
            : Translate(error);

    /// <summary>
    /// Translates a failure of the commit itself, after everything was written.
    /// </summary>
    /// <param name="error">The failure of the commit.</param>
    /// <param name="uncertainMessage">The caller-readable message that says how to reconcile.</param>
    /// <returns>The exception to throw instead, or null when the failure is not a storage failure.</returns>
    /// <remarks>Nothing tells whether a failed commit was applied, so the outcome is reported as unknown.</remarks>
    internal static ReviewStorageException? TranslateCommit(Exception error, string uncertainMessage) =>
        error is SqliteException or IOException
            ? new ReviewStorageException(ReviewStorageFailure.OutcomeUnknown, uncertainMessage, error)
            : null;
}
