using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Testing;

internal static class TestDatabase
{
    private static readonly Template s_template = new(CreateSchemaAsync);

    internal static Task CreateAsync(string path, CancellationToken cancellationToken = default) =>
        s_template.CopyAsync(path, cancellationToken);

    /// <summary>
    /// Shares a successful schema template without making a failed build permanent.
    /// </summary>
    internal sealed class Template(Func<Task<byte[]>> createSchema)
    {
        private readonly Lock _gate = new();
        private Task<byte[]>? _schema;

        internal async Task CopyAsync(string path, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] schema = await GetSchema().WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            string directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);
            // Publish only a complete copy. Cleanup owns the staging name even if the destination already exists.
            string staging = Path.Combine(directory, $".{Guid.NewGuid():N}.db-copy");
            try
            {
                await File.WriteAllBytesAsync(staging, schema, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(staging, path);
            }
            catch (Exception failure)
            {
                try
                {
                    File.Delete(staging);
                }
                catch (Exception cleanupFailure)
                {
                    throw new AggregateException(failure, cleanupFailure);
                }

                throw;
            }
        }

        private Task<byte[]> GetSchema()
        {
            lock (_gate)
            {
                if (_schema is null || _schema.IsFaulted || _schema.IsCanceled)
                {
                    // SQLite can run synchronously. Each caller must reach its own cancellation wait.
                    _schema = Task.Run(createSchema);
                }
                return _schema;
            }
        }
    }

    private static async Task<byte[]> CreateSchemaAsync()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("epic-test-schema-");
        string path = Path.Combine(directory.FullName, "empty.db");
        try
        {
            // The template has one owner. Closing its unpooled connection checkpoints WAL and releases the file even when preparation fails.
            var connection = new SqliteConnectionStringBuilder(EpicDatabase.ConnectionString(path)) { Pooling = false };
            DbContextOptions<EpicDbContext> options = new DbContextOptionsBuilder<EpicDbContext>().UseSqlite(connection.ConnectionString).Options;
            using var watchdog = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            await using (var database = new EpicDbContext(options))
            {
                await EpicDatabaseMigrator.ApplyAsync(database, watchdog.Token, preparationTimeout: CancellationToken.None);
            }

            return await File.ReadAllBytesAsync(path, watchdog.Token);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
