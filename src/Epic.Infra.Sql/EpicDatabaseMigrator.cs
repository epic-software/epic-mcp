using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sql;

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
        var applied = await ReadHistoryAsync(connection, cancellationToken);
        if (applied.Length > migrations.Length || !applied.SequenceEqual(migrations.Take(applied.Length)))
            throw new EpicDatabaseSchemaException();

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            if (applied.Length < migrations.Length)
                await db.Database.MigrateAsync(deadline.Token);
            await VerifyAsync(db, deadline.Token);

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

    /// <summary>Checks the deployed schema before a module begins serving.</summary>
    public static async ValueTask VerifyAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(databasePath))
            throw new EpicDatabaseSchemaException();
        await using var db = EpicDbContextFactory.Create(databasePath, SqliteOpenMode.ReadWrite);
        await db.Database.OpenConnectionAsync(cancellationToken);
        await VerifyAsync(db, cancellationToken);
    }

    private static async ValueTask VerifyAsync(EpicDbContext db, CancellationToken cancellationToken)
    {
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        var applied = await ReadHistoryAsync(connection, cancellationToken);
        if (!applied.SequenceEqual(db.Database.GetMigrations()))
            throw new EpicDatabaseSchemaException();
        if (db.Database.HasPendingModelChanges())
            throw new InvalidOperationException("The Epic database model has changes without an EF migration.");

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.name, c.name FROM sqlite_schema s, pragma_table_info(s.name) c WHERE s.type = 'table'
            """;
        var columns = new HashSet<(string Table, string Column)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            while (await reader.ReadAsync(cancellationToken))
                columns.Add((reader.GetString(0), reader.GetString(1)));

        foreach (var table in db.Model.GetRelationalModel().Tables)
            foreach (var column in table.Columns)
                if (!columns.Contains((table.Name, column.Name)))
                    throw new EpicDatabaseSchemaException($"Missing database column {table.Name}.{column.Name}.");
    }

    private static async Task<string[]> ReadHistoryAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        // A single read snapshot keeps another process's first migration from looking like an unversioned schema.
        using var transaction = connection.BeginTransaction(deferred: true);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT EXISTS (SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name = '__EFMigrationsHistory'),
                   EXISTS (SELECT 1 FROM sqlite_schema
                           WHERE name NOT GLOB 'sqlite_*'
                             AND name NOT IN ('__EFMigrationsHistory', '__EFMigrationsLock'));
            """;
        bool hasHistory;
        bool hasSchema;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            hasHistory = reader.GetBoolean(0);
            hasSchema = reader.GetBoolean(1);
        }

        var ids = new List<string>();
        if (hasHistory)
        {
            command.CommandText = """
                SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE BINARY;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                ids.Add(reader.GetString(0));
        }

        if (hasSchema && ids.Count == 0)
            throw new EpicDatabaseSchemaException();

        transaction.Commit();
        return [.. ids];
    }
}

/// <summary>
/// Gives operators a recovery path without exposing the configured file location.
/// </summary>
public sealed class EpicDatabaseSchemaException(string? detail = null) : InvalidOperationException(
    (detail is null ? "" : detail + " ") + "Unsupported Epic database schema. Use the database maintenance command to prepare a fresh absolute EPIC_DATABASE path, or use the Epic version that owns this file.");
