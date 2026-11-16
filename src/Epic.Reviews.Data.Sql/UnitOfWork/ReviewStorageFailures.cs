using System.Text.Json;
using Epic.Reviews.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Holds the one failure policy of the Reviews store.
/// </summary>
/// <remarks>
/// A provider fault, a damaged row and a failed integrity check become <see cref="ReviewStorageException"/> with
/// <see cref="ReviewStorageFailure.Unavailable"/>. A lost optimistic update becomes
/// <see cref="ReviewConflictException"/>. Everything else is not a storage failure and is left alone: business
/// exceptions, cancellation and programming errors pass through unchanged. The functions are pure and safe from
/// any thread.
/// </remarks>
internal static class ReviewStorageFailures
{
    private const string UnavailableMessage = "The review store is unavailable or contains invalid data.";
    private const string ConflictMessage = "The review was changed by another writer. Reload it and try again.";

    /// <summary>
    /// Translates a failure of a storage operation that did not reach its commit.
    /// </summary>
    /// <param name="error">The failure.</param>
    /// <returns>The exception to throw instead, or null when the failure is not a storage failure.</returns>
    internal static Exception? Translate(Exception error) => error switch
    {
        DbUpdateConcurrencyException => new ReviewConflictException(ConflictMessage, error),
        SqliteException or DbUpdateException or IOException or InvalidDataException or JsonException =>
            new ReviewStorageException(ReviewStorageFailure.Unavailable, UnavailableMessage, error),
        _ => null
    };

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
