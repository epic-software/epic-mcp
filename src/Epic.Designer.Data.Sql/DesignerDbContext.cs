using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Holds only Designer's tables for one operation on the prepared database.
/// </summary>
internal sealed class DesignerDbContext(DbContextOptions<DesignerDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) => SqliteStorageConventions.Configure(configurationBuilder);

    /// <inheritdoc/>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => DesignerDataModel.ConfigureRuntime(optionsBuilder);

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder) => DesignerDataModel.Configure(modelBuilder);
}
