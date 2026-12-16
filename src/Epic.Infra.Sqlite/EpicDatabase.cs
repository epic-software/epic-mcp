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
    public static string ResolvePath(string? configured = null) =>
        ResolveLinks(new FileInfo(ConfiguredPath(configured)));

    /// <summary>
    /// Retains the configured pathname as well as the resolved storage identity for path protection.
    /// </summary>
    public static string ConfiguredPath(string? configured = null)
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

    private static string ResolveLinks(FileSystemInfo entry, int remainingLinks = 40)
    {
        if (entry.LinkTarget is not null)
        {
            if (remainingLinks == 0)
            {
                throw new IOException("Epic could not resolve the database path.");
            }

            return ResolveLinks(entry.ResolveLinkTarget(returnFinalTarget: true)!, remainingLinks - 1);
        }

        DirectoryInfo? parent = entry is DirectoryInfo directory ? directory.Parent : ((FileInfo)entry).Directory;
        return parent is null ? entry.FullName : Path.Join(ResolveLinks(parent, remainingLinks), entry.Name);
    }

    /// <summary>
    /// Enforces referential integrity and pools writable connections to the shared file.
    /// </summary>
    /// <param name="path">The database file path, absolute or resolved by <see cref="ResolvePath"/>.</param>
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
