using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.DomainDrivenDesign.Data.Sql;

/// <summary>
/// Keeps definition edits in an operation-owned context without mapping Workspace registration.
/// </summary>
internal sealed class DomainDrivenDesignDbContext(DbContextOptions<DomainDrivenDesignDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model) => DomainDrivenDesignDataModel.Configure(model);

    /// <summary>
    /// Requires deployment to prepare the file before this adapter reads it.
    /// </summary>
    internal static DomainDrivenDesignDbContext Create(string path) => new(new DbContextOptionsBuilder<DomainDrivenDesignDbContext>()
        .UseSqlite(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadWrite)).Options);
}
