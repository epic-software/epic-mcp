using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Database.Migrations;

/// <summary>
/// Owns schema changes for the shared SQLite file.
/// </summary>
public static class EpicDatabaseMigrator
{
    /// <summary>
    /// Provisions a new database or advances a recognized migration history.
    /// </summary>
    public static async ValueTask ApplyAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        await using var db = EpicDbContextFactory.Create(databasePath);
        await ApplyAsync(db, cancellationToken);
    }

    /// <summary>
    /// Applies the same schema policy when the caller already owns a context.
    /// </summary>
    internal static async ValueTask ApplyAsync(EpicDbContext db, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        Directory.CreateDirectory(Path.GetDirectoryName(connection.DataSource)!);
        await db.Database.OpenConnectionAsync(cancellationToken);

        var migrations = db.Database.GetMigrations().ToArray();
        var applied = await SqliteSchemaValidationService.ReadHistoryAsync(connection, cancellationToken);
        if (applied.Length > migrations.Length || !applied.SequenceEqual(migrations.Take(applied.Length)))
            throw new SqliteSchemaException();

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            if (applied.Length < migrations.Length)
                await db.Database.MigrateAsync(deadline.Token);
            await VerifyCurrentAsync(db, deadline.Token);

            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode;";
            if (!Equals(await command.ExecuteScalarAsync(deadline.Token), "wal"))
            {
                command.CommandText = "PRAGMA journal_mode=WAL;";
                if (!Equals(await command.ExecuteScalarAsync(deadline.Token), "wal"))
                    throw new InvalidOperationException("Epic could not enable SQLite WAL mode.");
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Epic database preparation timed out. Check for active writers or an abandoned EF migration lock.");
        }
    }

    private static async ValueTask VerifyCurrentAsync(EpicDbContext db, CancellationToken cancellationToken)
    {
        var applied = await SqliteSchemaValidationService.ReadHistoryAsync((SqliteConnection)db.Database.GetDbConnection(), cancellationToken);
        if (!applied.SequenceEqual(db.Database.GetMigrations()))
            throw new SqliteSchemaException();
        if (db.Database.HasPendingModelChanges())
            throw new InvalidOperationException("The Epic database model has changes without an EF migration.");

        await SqliteSchemaValidationService.VerifyColumnsAsync(db, null, cancellationToken);
    }

}
