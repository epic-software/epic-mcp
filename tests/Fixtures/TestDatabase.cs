using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;

namespace Epic.Testing;

internal static class TestDatabase
{
    private static readonly Lazy<Task<byte[]>> s_schema = new(CreateSchemaAsync);

    internal static async Task CreateAsync(string path, CancellationToken cancellationToken = default)
    {
        byte[] schema = await s_schema.Value.WaitAsync(cancellationToken);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await file.WriteAsync(schema, cancellationToken);
    }

    private static async Task<byte[]> CreateSchemaAsync()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("epic-test-schema-");
        string path = Path.Combine(directory.FullName, "empty.db");
        try
        {
            await EpicDatabaseMigrator.ApplyAsync(path);
            // Closing the template's last connection checkpoints its WAL before we read the file.
            using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path));
            SqliteConnection.ClearPool(connection);
            return await File.ReadAllBytesAsync(path);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
