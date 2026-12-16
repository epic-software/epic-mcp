using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Holds Designer's tables, and the record of requests that its typed requests write, for one operation on the prepared
/// database.
/// </summary>
internal sealed class DesignerDbContext(DbContextOptions<DesignerDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) => SqliteStorageConventions.Configure(configurationBuilder);

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        DesignerDataModel.Configure(modelBuilder);
        // Typed requests of Designer add their row to the record of requests inside the write that applies them.
        RequestLedger.Configure(modelBuilder);
    }
}
