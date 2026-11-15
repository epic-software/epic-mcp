using Epic.Infra.Sqlite;
using Epic.Workspace;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Keeps this module tracking and mapping independent of other module models.
/// </summary>
internal sealed class WorkspaceDbContext(DbContextOptions<WorkspaceDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model) => WorkspaceDataModel.Configure(model);
    /// <summary>
    /// Creates an operation-owned context for the selected database file and access mode.
    /// </summary>
    /// <param name="path">The SQLite database file path.</param>
    /// <param name="mode">The open mode; the default requires an existing database.</param>
    /// <returns>A new context that the caller must dispose. No connection or transaction is borrowed.</returns>
    internal static WorkspaceDbContext Create(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite) => new(new DbContextOptionsBuilder<WorkspaceDbContext>().UseSqlite(EpicDatabase.ConnectionString(path, mode)).Options);
}
