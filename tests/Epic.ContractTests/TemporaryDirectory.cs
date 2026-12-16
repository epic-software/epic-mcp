using System.Collections.Concurrent;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;

namespace Epic.ContractTests;

/// <summary>
/// Owns each case's files and releases the SQLite pools rooted in that directory before deletion.
/// </summary>
internal sealed class TemporaryDirectory : IDisposable
{
    private readonly ConcurrentDictionary<string, byte> _customPools = new();

    internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "epic-contracts", Guid.NewGuid().ToString("N"));

    internal TemporaryDirectory() => Directory.CreateDirectory(Path);

    /// <summary>
    /// Records a test-specific connection string so teardown can clear its exact pool.
    /// </summary>
    internal string TrackSqlitePool(string connectionString)
    {
        _customPools.TryAdd(connectionString, 0);
        return connectionString;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!Directory.Exists(Path))
        {
            return;
        }

        // Skip directory links so a filesystem test never reaches into another fixture's paths.
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string database in Directory.EnumerateFiles(Path, "*.db", options))
        {
            ClearPool(EpicDatabase.ConnectionString(database));
            ClearPool(EpicDatabase.ConnectionString(database, SqliteOpenMode.ReadWrite));
        }

        foreach (string connectionString in _customPools.Keys)
        {
            ClearPool(connectionString);
        }

        Directory.Delete(Path, recursive: true);
    }

    private static void ClearPool(string connectionString)
    {
        using var connection = new SqliteConnection(connectionString);
        SqliteConnection.ClearPool(connection);
    }
}
