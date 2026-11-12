using Epic.Index;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Keeps this module tracking and mapping independent of other module models.
/// </summary>
internal sealed class IndexDbContext(DbContextOptions<IndexDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model) => IndexDataModel.Configure(model);
    /// <summary>
    /// Creates an operation-owned context for the selected database file and access mode.
    /// </summary>
    /// <param name="path">The database file path interpreted by the shared SQLite connection policy.</param>
    /// <param name="mode">The open mode; the default requires an existing database.</param>
    /// <returns>A new context that the caller must dispose. No connection or transaction is borrowed.</returns>
    internal static IndexDbContext Create(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite) => new(new DbContextOptionsBuilder<IndexDbContext>().UseSqlite(EpicDatabase.ConnectionString(path, mode)).Options);
    /// <summary>
    /// Keeps typed queries in the caller snapshot without owning its connection or transaction.
    /// </summary>
    /// <param name="connection">The caller-owned open connection.</param>
    /// <param name="transaction">The active transaction on that connection.</param>
    /// <returns>A new context to dispose after the read. The caller retains connection and transaction ownership.</returns>
    internal static IndexDbContext Borrow(SqliteConnection connection, SqliteTransaction transaction)
    {
        var context = new IndexDbContext(new DbContextOptionsBuilder<IndexDbContext>().UseSqlite(connection).Options);
        context.Database.UseTransaction(transaction);
        return context;
    }
}
