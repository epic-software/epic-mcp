using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Findings.Persistence;

/// <summary>
/// Prepares the Findings database for any host using the same EF migrations and connection policy.
/// </summary>
public static class FindingsDatabaseMigrator
{
    /// <summary>
    /// Creates or upgrades a SQLite file using the generated schema migrations.
    /// </summary>
    /// <param name="databasePath">SQLite file path. Relative paths resolve from the caller's working directory.</param>
    /// <param name="cancellationToken">Cancellation for migration.</param>
    public static ValueTask ApplyAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var options = new DbContextOptionsBuilder<FindingsDbContext>()
            .UseSqlite(FindingsDatabase.ConnectionString(Path.GetFullPath(databasePath))).Options;
        return ApplyAsync(new MigrationContextFactory(options), cancellationToken);
    }

    /// <summary>
    /// Applies the same initialization using the host's context factory.
    /// </summary>
    internal static async ValueTask ApplyAsync(IDbContextFactory<FindingsDbContext> factory,
        CancellationToken cancellationToken)
    {
        await using (var db = await factory.CreateDbContextAsync(cancellationToken))
        {
            var path = db.Database.GetDbConnection().DataSource;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await db.Database.OpenConnectionAsync(cancellationToken);
            await using (var command = db.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = "SELECT 1 FROM pragma_table_info('findings') WHERE name = 'operation_key' " +
                    "UNION ALL SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'finding_remark_links'";
                if (await command.ExecuteScalarAsync(cancellationToken) is not null)
                    throw new LegacyFindingsDatabaseException();
            }

            await db.Database.MigrateAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);
        }
    }

    private sealed class MigrationContextFactory(DbContextOptions<FindingsDbContext> options) : IDbContextFactory<FindingsDbContext>
    {
        public FindingsDbContext CreateDbContext() => new(options);
    }
}

/// <summary>
/// Provides a path-free recovery diagnostic for the original schema.
/// </summary>
internal sealed class LegacyFindingsDatabaseException() : InvalidOperationException(
    "Legacy Findings database requires explicit migration or a new database. Select a new database path.");
