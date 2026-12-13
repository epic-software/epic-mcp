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
    /// Names the process variable that carries the database path of a local installation.
    /// </summary>
    /// <remarks>
    /// Only the entry point of a program reads it, once at start, and hands the resolved path to what it composes.
    /// A module, an adapter and a maintenance command receive the path and read nothing from the process.
    /// </remarks>
    public const string PathVariable = "EPIC_DATABASE";

    /// <summary>
    /// Resolves the configured path, or the user's default database when none is configured.
    /// </summary>
    /// <param name="configured">The absolute path a program was configured with, or null or blank for the user's default database.</param>
    /// <returns>The full path of the database file.</returns>
    /// <exception cref="ArgumentException">The configured path is not absolute.</exception>
    /// <remarks>
    /// Reads nothing from the process, so the same input gives the same path in every host and every test. A
    /// program that honours <see cref="PathVariable"/> passes its value here.
    /// </remarks>
    public static string ResolvePath(string? configured)
    {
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
    /// Checks a database path that a caller must supply and returns it in full.
    /// </summary>
    /// <param name="path">The absolute path of the database file.</param>
    /// <returns>The full path of the database file.</returns>
    /// <exception cref="ArgumentException">The path is null, blank or not absolute.</exception>
    /// <remarks>
    /// Unlike <see cref="ResolvePath"/> it has no default: what is composed on a database names that database, so a
    /// missing path fails here and never becomes the database of the person who runs the process.
    /// </remarks>
    public static string RequirePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return ResolvePath(path);
    }

    /// <summary>
    /// Enforces referential integrity and pools writable connections to the shared file.
    /// </summary>
    /// <param name="path">The absolute database file path.</param>
    /// <param name="mode">The open mode. The default creates a missing file.</param>
    /// <returns>The connection string of the shared database policy.</returns>
    /// <exception cref="ArgumentException">The path is null, blank or not absolute.</exception>
    /// <remarks>
    /// The provider can reuse idle writable connections. It can also close them while the process is
    /// running, so SQLite may remove the WAL and SHM sidecars before the process exits. Stop clients
    /// before moving or replacing the database, even when no sidecars are visible.
    /// </remarks>
    public static string ConnectionString(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        return new SqliteConnectionStringBuilder
        {
            DataSource = RequirePath(path),
            Mode = mode,
            Pooling = mode != SqliteOpenMode.ReadOnly,
            ForeignKeys = true,
            DefaultTimeout = 30
        }.ToString();
    }

    /// <summary>
    /// Creates the folder and an empty database file that only their owner can read, before SQLite creates them.
    /// </summary>
    /// <param name="path">The absolute database file path.</param>
    /// <remarks>
    /// SQLite creates a database readable by every local account unless the process mask forbids it, and gives
    /// its WAL and journal files the mode of the database. The database holds pull request text, so a new one
    /// starts private. An existing folder or file keeps the mode its owner chose. Windows needs no change: a
    /// file under the user profile inherits an access list for that user. Safe when two preparers race.
    /// </remarks>
    public static void CreatePrivateFile(string path)
    {
        string directory = Path.GetDirectoryName(path)!;
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
            return;
        }

        Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        if (File.Exists(path))
        {
            return;
        }

        try
        {
            // An empty file is a valid new database.
            using var file = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            });
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another preparer created the file between the check and the create.
        }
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
