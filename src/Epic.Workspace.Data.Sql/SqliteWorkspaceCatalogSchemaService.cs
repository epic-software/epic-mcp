using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Validates the catalog projection inside its persistence owner.
/// </summary>
public static class SqliteWorkspaceCatalogSchemaService
{
    /// <summary>
    /// Keeps consumer startup checks independent of Workspace operations.
    /// </summary>
    /// <param name="path">The existing SQLite database file.</param>
    /// <param name="cancellationToken">Cancels opening the database and checking its projection.</param>
    /// <returns>Completion when the required catalog tables and columns can be queried.</returns>
    /// <remarks>Empty EF projections validate columns without loading business rows or applying migrations.</remarks>
    public static async ValueTask VerifyReadyAsync(string path, CancellationToken cancellationToken)
    {
        await using var db = WorkspaceDbContext.Create(path, SqliteOpenMode.ReadOnly);
        try
        {
            await db.Set<WorkspaceRow>().AsNoTracking().Take(0).ToArrayAsync(cancellationToken);
            await db.Set<WorkspaceRepositoryRow>().AsNoTracking().Take(0).ToArrayAsync(cancellationToken);
            await db.Set<RepositoryRow>().AsNoTracking().Take(0).ToArrayAsync(cancellationToken);
            await db.Set<RepositoryRemoteRow>().AsNoTracking().Take(0).ToArrayAsync(cancellationToken);
            await db.Set<ProviderConnectionRow>().AsNoTracking().Take(0).ToArrayAsync(cancellationToken);
        }
        catch (SqliteException error) when (error.SqliteErrorCode == 1)
        {
            throw new SqliteSchemaException();
        }
    }
}
