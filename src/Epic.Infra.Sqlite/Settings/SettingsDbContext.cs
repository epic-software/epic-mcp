using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace Epic.Infra.Sqlite;

/// <summary>Tracks only generic settings documents.</summary>
internal sealed class SettingsDbContext(DbContextOptions<SettingsDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model) => SettingsDataModel.Configure(model);
    /// <summary>Bounds tracking to one settings operation.</summary>
    internal static SettingsDbContext Create(string path) => new(new DbContextOptionsBuilder<SettingsDbContext>().UseSqlite(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadWrite)).Options);
}
