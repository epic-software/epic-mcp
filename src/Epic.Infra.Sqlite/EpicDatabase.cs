using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Infra.Sqlite;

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
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Epic", "epic.db");
        }

        if (!Path.IsPathFullyQualified(configured))
        {
            throw new ArgumentException("Use an absolute Epic database path.", nameof(configured));
        }

        return Path.GetFullPath(configured);
    }

    /// <summary>
    /// Enforces referential integrity and pools writable connections to the shared file.
    /// </summary>
    /// <param name="path">The database file path, absolute or resolved by <see cref="ResolvePath"/>.</param>
    /// <param name="mode">The open mode. The default creates a missing file.</param>
    /// <returns>The connection string of the shared database policy.</returns>
    /// <exception cref="ArgumentException">The path is null, blank or not absolute.</exception>
    /// <remarks>
    /// Writable connections are pooled. An operation still opens and closes its own connection, but the provider keeps
    /// the file open in between, so the next operation does not open the file and read the schema again. A
    /// process therefore holds the file, and its SQLite sidecar files, until it exits or calls
    /// <see cref="ReleasePooledConnections"/>.
    /// </remarks>
    public static string ConnectionString(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new SqliteConnectionStringBuilder
        {
            DataSource = ResolvePath(path),
            Mode = mode,
            Pooling = mode != SqliteOpenMode.ReadOnly,
            ForeignKeys = true,
            DefaultTimeout = 30
        }.ToString();
    }

    /// <summary>
    /// Closes the pooled connections of this process, so a database file can be deleted, moved or replaced.
    /// </summary>
    /// <remarks>
    /// Call it before this process hands a database file to something else: a maintenance command that
    /// finishes, a test that deletes its folder. A connection that is in use is closed when it is returned.
    /// When the last connection to a file is a writable one, closing it lets SQLite checkpoint and remove
    /// the sidecar files. The next operation opens a new connection. Safe from any thread.
    /// </remarks>
    public static void ReleasePooledConnections() => SqliteConnection.ClearAllPools();

    /// <summary>
    /// Shares provider settings between dependency injection and design-time tooling.
    /// </summary>
    public static void Configure(DbContextOptionsBuilder options, string databasePath, SqliteOpenMode mode = SqliteOpenMode.ReadWrite) =>
        options.UseSqlite(ConnectionString(databasePath, mode));
}
