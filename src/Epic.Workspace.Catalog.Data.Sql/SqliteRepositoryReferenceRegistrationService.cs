using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Workspace.Catalog.Data.Sql;

/// <summary>
/// Retains observation-only repository identities without inventing Workspace membership.
/// </summary>
public static class SqliteRepositoryReferenceRegistrationService
{
    /// <summary>
    /// Uses the caller transaction so concurrent identical admissions retain one reference.
    /// </summary>
    /// <param name="context">The SQLite context whose current transaction should include the reference admission.</param>
    /// <param name="repositoryId">The caller-admitted catalog repository identity in canonical GUID text.</param>
    /// <remarks>
    /// An immediate writer transaction serializes the existence check and tracked insert.
    /// Existing registrations stay unchanged. The separate tracker never saves caller changes.
    /// A caller transaction retains commit and rollback ownership; otherwise this operation commits its own transaction.
    /// </remarks>
    public static void EnsureReference(DbContext context, string repositoryId)
    {
        if (context.Database.GetDbConnection().State != System.Data.ConnectionState.Open) context.Database.OpenConnection();
        using var db = WorkspaceCatalogDbContext.Borrow((SqliteConnection)context.Database.GetDbConnection(),
            (SqliteTransaction?)context.Database.CurrentTransaction?.GetDbTransaction());
        using var transaction = context.Database.CurrentTransaction is null ? db.Database.BeginTransaction() : null;
        if (!db.Set<CatalogRepositoryRow>().Any(row => row.RepositoryId == repositoryId))
        {
            db.Add(new CatalogRepositoryRow(repositoryId, Guid.Empty.ToString("D"), "Unknown", null));
            db.SaveChanges();
        }
        transaction?.Commit();
    }
}
