using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Gives SQLite the same culture-independent Unicode search semantics as the application.
/// </summary>
internal static class ReviewTextSearch
{
    /// <summary>
    /// The name of the SQL function that queries call for <see cref="Contains"/>.
    /// </summary>
    internal const string FunctionName = "epic_contains";

    /// <summary>
    /// Tells whether a text contains a term, ignoring case and nothing else.
    /// </summary>
    /// <param name="value">The stored text.</param>
    /// <param name="term">The search term, taken literally.</param>
    /// <returns>True when the term occurs. Accents are significant and search metacharacters have no meaning.</returns>
    public static bool Contains(string value, string term) =>
        value.Contains(term, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Registers the Reviews SQL functions on every connection a Reviews context opens.
/// </summary>
/// <remarks>
/// A SQLite function belongs to one connection. Registering it here, for every opened connection, means that a
/// query that uses the function cannot run on a connection that lacks it. Stateless and safe to share.
/// </remarks>
internal sealed class ReviewFunctionsInterceptor : DbConnectionInterceptor
{
    /// <inheritdoc/>
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Register(connection);

    /// <inheritdoc/>
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Register(connection);
        return Task.CompletedTask;
    }

    private static void Register(DbConnection connection)
    {
        if (connection is SqliteConnection sqlite)
        {
            sqlite.CreateFunction<string, string, bool>(ReviewTextSearch.FunctionName, ReviewTextSearch.Contains, isDeterministic: true);
        }
    }
}
