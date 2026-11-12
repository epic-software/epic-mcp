using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Epic.Database.Migrations;

/// <summary>
/// Builds the migration model without starting any MCP module.
/// </summary>
internal sealed class EpicDbContextFactory : IDesignTimeDbContextFactory<EpicDbContext>
{
    /// <inheritdoc/>
    public EpicDbContext CreateDbContext(string[] args) => Create(EpicDatabase.ResolvePath(args.SingleOrDefault()));

    /// <summary>
    /// Opens independent units of work with the same settings as the module.
    /// </summary>
    internal static EpicDbContext Create(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate) => new(Options(path, mode));

    /// <summary>
    /// Shares the adapter options with the maintenance tool.
    /// </summary>
    internal static DbContextOptions<EpicDbContext> Options(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        var options = new DbContextOptionsBuilder<EpicDbContext>();
        EpicDatabase.Configure(options, path, mode);
        return options.Options;
    }
}
