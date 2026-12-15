using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging;

namespace Epic.Infra.Sqlite;

/// <summary>Checks storage structure without loading any module model or migration assembly.</summary>
public static class SqliteSchemaValidationService
{
    /// <summary>
    /// Keeps schema recovery diagnostics visible without exposing provider failures or database paths.
    /// </summary>
    public static async ValueTask ReportFailureAsync(Func<ValueTask> verify, ILogger? logger)
    {
        try { await verify(); }
        catch (SqliteSchemaException error)
        {
            logger?.LogError("{Recovery}", error.Message);
            throw;
        }
    }
    /// <summary>Checks a module-owned model against a prepared file before it serves requests.</summary>
    public static ValueTask VerifyAsync(DbContext db, string requiredMigration, CancellationToken cancellationToken) =>
        VerifyAsync(db, [requiredMigration], cancellationToken);

    /// <summary>
    /// Some migrations change only indexes. Column checks alone would accept a partial deployment.
    /// </summary>
    public static async ValueTask VerifyAsync(DbContext db, string[] requiredMigrations, CancellationToken cancellationToken)
    {
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        if (!File.Exists(connection.DataSource))
        {
            throw new SqliteSchemaException();
        }

        await db.Database.OpenConnectionAsync(cancellationToken);
        var applied = await ReadHistoryAsync(connection, cancellationToken);
        if (!requiredMigrations.All(migration => applied.Any(id => id.EndsWith("_" + migration, StringComparison.Ordinal))))
        {
            throw new SqliteSchemaException();
        }

        await VerifyColumnsAsync(db, null, cancellationToken);
    }

    /// <summary>Checks required columns and rejects extra columns on tables that a migration will rebuild.</summary>
    public static async ValueTask VerifyProjectionAsync(
        SqliteConnection connection, (string Table, string[] Columns)[] requirements, CancellationToken cancellationToken,
        SqliteTransaction? transaction = null, IReadOnlySet<string>? rebuiltTables = null)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT s.name, c.name FROM sqlite_schema s, pragma_table_xinfo(s.name) c WHERE s.type = 'table'";
        var columns = new HashSet<(string Table, string Column)>();
        await using (SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        foreach ((string? table, string[]? required) in requirements)
        {
            foreach (var column in required)
            {
                if (!columns.Contains((table, column)))
                {
                    throw new SqliteSchemaException($"Missing database column {table}.{column}.");
                }
            }

            if (rebuiltTables?.Contains(table) == true)
            {
                foreach ((string actualTable, string actualColumn) in columns)
                {
                    if (actualTable == table && !required.Contains(actualColumn, StringComparer.Ordinal))
                    {
                        throw new SqliteSchemaException($"Unexpected database column {table}.{actualColumn}.");
                    }
                }
            }
        }
    }

    /// <summary>Verifies mapped columns without reading stored business rows.</summary>
    public static async ValueTask VerifyColumnsAsync(DbContext db, string[]? tables, CancellationToken cancellationToken)
    {
        await using DbCommand command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            SELECT s.name, c.name FROM sqlite_schema s, pragma_table_xinfo(s.name) c WHERE s.type = 'table'
            """;
        var columns = new HashSet<(string Table, string Column)>();
        await using (DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        IRelationalModel model = db.Model.GetRelationalModel();
        foreach (var table in tables ?? model.Tables.Select(table => table.Name))
        {
            ITable required = model.FindTable(table, null)
                ?? throw new InvalidOperationException($"Readiness scope refers to an unknown table {table}.");
            foreach (IColumn column in required.Columns)
            {
                if (!columns.Contains((table, column.Name)))
                {
                    throw new SqliteSchemaException($"Missing database column {table}.{column.Name}.");
                }
            }
        }
    }


    /// <summary>Reads migration identities in one snapshot during concurrent provisioning.</summary>
    public static async Task<string[]> ReadHistoryAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        // A single read snapshot keeps another process's first migration from looking like an unversioned schema.
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
        string[] ids = await ReadHistoryAsync(transaction, cancellationToken);
        transaction.Commit();
        return ids;
    }

    /// <summary>Reads and validates history within a transaction owned by the schema preparer.</summary>
    public static async Task<string[]> ReadHistoryAsync(SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        SqliteConnection connection = transaction.Connection ?? throw new InvalidOperationException("The schema transaction is no longer active.");
        await using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT EXISTS (SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name = '__EFMigrationsHistory'),
                   EXISTS (SELECT 1 FROM sqlite_schema
                           WHERE name NOT GLOB 'sqlite_*'
                             AND name NOT IN ('__EFMigrationsHistory', '__EFMigrationsLock'));
            """;
        bool hasHistory;
        bool hasSchema;
        await using (SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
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
            await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                ids.Add(reader.GetString(0));
            }
        }

        if (hasSchema && ids.Count == 0)
        {
            throw new SqliteSchemaException();
        }

        return [.. ids];
    }
}
