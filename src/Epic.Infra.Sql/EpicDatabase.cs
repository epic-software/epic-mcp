using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sql;

/// <summary>
/// Keeps every adapter and maintenance command on the same local database policy.
/// </summary>
public static class EpicDatabase
{
    /// <summary>
    /// Resolves the explicit path, the process override, or the user's default database.
    /// </summary>
    public static string ResolvePath(string? configured = null)
    {
        configured ??= Environment.GetEnvironmentVariable("EPIC_DATABASE");
        if (string.IsNullOrWhiteSpace(configured))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Epic", "epic.db");

        if (!Path.IsPathFullyQualified(configured))
            throw new ArgumentException("Use an absolute Epic database path.", nameof(configured));

        return Path.GetFullPath(configured);
    }

    /// <summary>
    /// Enforces referential integrity for every connection to the shared file.
    /// </summary>
    public static string ConnectionString(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new SqliteConnectionStringBuilder
        {
            DataSource = ResolvePath(path),
            Mode = mode,
            Pooling = false,
            ForeignKeys = true,
            DefaultTimeout = 30
        }.ToString();
    }

    /// <summary>Creates one context per operation without coupling module lifetimes.</summary>
    public static void AddEpicPersistence(this IServiceCollection services, string path) =>
        services.AddDbContextFactory<EpicDbContext>(options => Configure(options, path));

    /// <summary>
    /// Shares provider settings between dependency injection and design-time tooling.
    /// </summary>
    public static void Configure(DbContextOptionsBuilder options, string databasePath, SqliteOpenMode mode = SqliteOpenMode.ReadWrite) =>
        options.UseSqlite(ConnectionString(databasePath, mode));
}
