using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sql;

/// <summary>Identifies a feature's readiness boundary in the shared SQLite file.</summary>
public enum EpicDatabaseFeature
{
    /// <summary>Requires review data and provider repository identity.</summary>
    Reviews,
    /// <summary>Requires workspace registration, definitions and settings.</summary>
    Workspace,
    /// <summary>Requires Index storage and registered workspace destinations.</summary>
    Index
}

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

    /// <summary>Checks the feature's own schema and shared tables it needs before serving.</summary>
    public static async ValueTask VerifyAsync(string databasePath, EpicDatabaseFeature feature, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(databasePath))
            throw new EpicDatabaseSchemaException();
        await using var db = EpicDbContextFactory.Create(databasePath, SqliteOpenMode.ReadWrite);
        await db.Database.OpenConnectionAsync(cancellationToken);
        var (requiredMigration, tables) = Scope(feature);
        var applied = await ReadHistoryAsync((SqliteConnection)db.Database.GetDbConnection(), cancellationToken);
        if (!applied.SequenceEqual(db.Database.GetMigrations().Take(applied.Length)) ||
            !applied.Any(id => id.EndsWith("_" + requiredMigration, StringComparison.Ordinal)))
            throw new EpicDatabaseSchemaException();

        await VerifyColumnsAsync(db, tables, cancellationToken);
    }

    private static (string RequiredMigration, string[] Tables) Scope(EpicDatabaseFeature feature) => feature switch
    {
        EpicDatabaseFeature.Reviews => (nameof(Migrations.ResolveHostedRepositoryIdentity),
            ["Settings", "Workspaces", "WorkspaceRepositories", "WorkspacePullRequestReviews",
                "Repositories", "RepositoryRemotes", "ProviderConnections", "PullRequests", "ContentRevisions",
                "Findings", "FindingNotes", "FindingRegistrationReceipts", "FindingDisplayNumbers", "Flags",
                "FlagDecisions", "FlagDisplayNumbers"]),
        EpicDatabaseFeature.Workspace => (nameof(Migrations.ScopePullRequestIdentity),
            ["Settings", "Workspaces", "WorkspaceRepositories", "Repositories",
                "BoundedContexts", "Concepts", "ConceptFields", "ConceptRelationships"]),
        EpicDatabaseFeature.Index => (nameof(Migrations.AddIndexProjectWorkspaceAndPageHierarchy),
            ["Workspaces", "Indexes", "IndexProjectWorkspaces", "IndexFolders", "IndexDocuments", "IndexDocumentPayloads", "IndexSummaryRequests",
                "IndexDossiers", "IndexRecordings", "IndexRecordingRevisions", "IndexStatementRevisions",
                "IndexDossierRevisions", "IndexDossierPageLinks", "IndexDossierSources"]),
        _ => throw new ArgumentOutOfRangeException(nameof(feature))
    };

    private static async ValueTask VerifyCurrentAsync(EpicDbContext db, CancellationToken cancellationToken)
    {
        var applied = await ReadHistoryAsync((SqliteConnection)db.Database.GetDbConnection(), cancellationToken);
        if (!applied.SequenceEqual(db.Database.GetMigrations()))
            throw new EpicDatabaseSchemaException();
        if (db.Database.HasPendingModelChanges())
            throw new InvalidOperationException("The Epic database model has changes without an EF migration.");

        await VerifyColumnsAsync(db, null, cancellationToken);
    }

    private static async ValueTask VerifyColumnsAsync(EpicDbContext db, string[]? tables, CancellationToken cancellationToken)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            SELECT s.name, c.name FROM sqlite_schema s, pragma_table_xinfo(s.name) c WHERE s.type = 'table'
            """;
        var columns = new HashSet<(string Table, string Column)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            while (await reader.ReadAsync(cancellationToken))
                columns.Add((reader.GetString(0), reader.GetString(1)));

        var model = db.Model.GetRelationalModel();
        foreach (var table in tables ?? model.Tables.Select(table => table.Name))
        {
            var required = model.FindTable(table, null)
                ?? throw new InvalidOperationException($"Readiness scope refers to an unknown table {table}.");
            foreach (var column in required.Columns)
                if (!columns.Contains((table, column.Name)))
                    throw new EpicDatabaseSchemaException($"Missing database column {table}.{column.Name}.");
        }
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
