using System.Text.Json;
using Epic.Index;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Holds the one failure policy of the Index store.
/// </summary>
/// <remarks>
/// A provider fault, an unavailable Workspace lookup, a rejected save, an I/O fault and a damaged row become <see cref="IndexStorageException"/>.
/// The policy decides by exception type alone. So an <see cref="InvalidDataException"/>,
/// <see cref="IOException"/> or <see cref="JsonException"/> that a programming error throws inside an
/// operation is reported as a storage failure as well. Every other type is left alone: business
/// exceptions, cancellation and argument or state errors pass through unchanged. A key that already
/// exists gets no answer of its own: every insert is checked under the writer lock first, so a
/// collision that still happens is a storage failure. The function is pure and safe from any thread.
/// </remarks>
internal static class IndexStorageFailures
{
    private const string UnavailableMessage = "Epic could not access or update the Index database.";

    /// <summary>
    /// Translates a failure of a storage operation.
    /// </summary>
    /// <param name="error">The failure.</param>
    /// <returns>The exception to throw instead, or null when the failure is not a storage failure.</returns>
    internal static IndexStorageException? Translate(Exception error) =>
        error is SqliteException or DbUpdateException or IOException or InvalidDataException or JsonException
            or WorkspaceStorageException { OutcomeUnknown: false }
            ? new IndexStorageException(UnavailableMessage, error)
            : null;
}
