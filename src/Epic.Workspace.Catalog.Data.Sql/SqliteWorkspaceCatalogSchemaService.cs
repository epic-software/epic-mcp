using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Catalog.Data.Sql;

/// <summary>
/// Validates the catalog projection without importing Workspace aggregates.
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
        await using var db = WorkspaceCatalogDbContext.Create(path);
        try
        {
            await db.Set<CatalogWorkspaceRow>().AsNoTracking().Take(0).ToArrayAsync(cancellationToken);
            await db.Set<CatalogCheckoutRow>().AsNoTracking().Take(0).ToArrayAsync(cancellationToken);
            await db.Set<CatalogRepositoryRow>().AsNoTracking().Take(0).ToArrayAsync(cancellationToken);
            await db.Set<CatalogRemoteRow>().AsNoTracking().Take(0).ToArrayAsync(cancellationToken);
            await db.Set<CatalogProviderRow>().AsNoTracking().Take(0).ToArrayAsync(cancellationToken);
        }
        catch (SqliteException error) when (error.SqliteErrorCode == 1)
        {
            throw new SqliteSchemaException();
        }
    }
}
