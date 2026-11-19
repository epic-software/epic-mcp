using System.Text.Json;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Database.Migrations;

/// <summary>
/// Owns schema changes for the shared SQLite file.
/// </summary>
public static class EpicDatabaseMigrator
{
    // The complete history of the last build before the migrations were consolidated into one baseline.
    // A database behind this point must first be prepared by that build.
    private static readonly string[] s_supersededHistory =
    [
        "20261105003939_EpicBaseline",
        "20261105055606_RemoveLegacyReviewMetadata",
        "20261105135755_MapReviewAggregates",
        "20261105143003_AddSettings",
        "20261107081654_AddWorkspacePullRequestReviews",
        "20261107173100_ScopePullRequestIdentity",
        "20261108034127_ResolveHostedRepositoryIdentity",
        "20261108190535_AddDossierNavigation",
        "20261108223725_AddDossierExecutiveSummary",
        "20261109000927_RecordDossierRevisionTimes",
        "20261109005400_AddIndexProjectWorkspaceAndPageHierarchy",
        "20261112022509_AddSettingsDocuments",
        "20261112042616_RemoveIndexProjectWorkspaces",
        "20261112061903_PersistConfigurationSpecs",
        "20261112170526_IsolateModulePersistence",
        "20261112190516_AddIndexUploadReceipts",
        "20261112203707_AddWorkspaceContextBindings",
        "20261114094854_AddFindingCommentPublications",
    ];

    /// <summary>
    /// Provisions a new database or advances a recognized migration history.
    /// </summary>
    public static async ValueTask ApplyAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(databasePath);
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
        if (applied.SequenceEqual(s_supersededHistory))
        {
            applied = await AdoptBaselineAsync(db, connection, migrations[0], cancellationToken);
        }

        // The UTC migration also shipped on the SQL base without the independent issue table.
        // EF can apply the missing table migration once the rest of that exact history is recognized.
        bool sqlBase = applied is ["20261114183144_ConsolidatedBaseline", "20261119120319_StoreReviewTimesInUtc"];
        if (!sqlBase && (applied.Length > migrations.Length || !applied.SequenceEqual(migrations.Take(applied.Length))))
        {
            throw new SqliteSchemaException();
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            if (applied.Length < migrations.Length)
            {
                await db.Database.MigrateAsync(deadline.Token);
            }

            await VerifyCurrentAsync(db, deadline.Token);

            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode;";
            if (!Equals(await command.ExecuteScalarAsync(deadline.Token), "wal"))
            {
                command.CommandText = "PRAGMA journal_mode=WAL;";
                if (!Equals(await command.ExecuteScalarAsync(deadline.Token), "wal"))
                {
                    throw new InvalidOperationException("Epic could not enable SQLite WAL mode.");
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Epic database preparation timed out. Check for active writers or an abandoned EF migration lock.");
        }
    }

    /// <summary>
    /// Records the baseline for a database that already holds the schema the superseded migrations ended at.
    /// </summary>
    private static async ValueTask<string[]> AdoptBaselineAsync(EpicDbContext db, SqliteConnection connection, string baseline, CancellationToken cancellationToken)
    {
        // Only the recorded history changes, so a file that does not hold the expected schema is left untouched.
        // The expected schema is the one the baseline recorded, not the current model: migrations after the
        // baseline add tables and columns that a database from the superseded history cannot have yet.
        await SqliteSchemaValidationService.VerifyProjectionAsync(connection, ReadSchemaAfter(db, baseline), cancellationToken);

        await using (SqliteTransaction transaction = connection.BeginTransaction())
        await using (SqliteCommand command = connection.CreateCommand())
        {
            // Removing only the superseded rows keeps this safe to repeat when another process adopts the baseline first.
            command.Transaction = transaction;
            command.CommandText = """
                DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" IN (SELECT value FROM json_each($superseded));
                INSERT OR IGNORE INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ($baseline, $version);
                """;
            command.Parameters.AddWithValue("$superseded", JsonSerializer.Serialize(s_supersededHistory));
            command.Parameters.AddWithValue("$baseline", baseline);
            command.Parameters.AddWithValue("$version", ProductInfo.GetVersion());
            await command.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await SqliteSchemaValidationService.ReadHistoryAsync(connection, cancellationToken);
    }

    /// <summary>
    /// Lists the tables and columns a migration leaves behind, read from the model the migration itself recorded.
    /// </summary>
    private static (string Table, string[] Columns)[] ReadSchemaAfter(EpicDbContext db, string migrationId)
    {
        IMigrationsAssembly assembly = db.GetService<IMigrationsAssembly>();
        Migration migration = assembly.CreateMigration(assembly.Migrations[migrationId], db.Database.ProviderName!);
        IModel recorded = migration.TargetModel;
        if (recorded is IMutableModel mutable)
        {
            recorded = mutable.FinalizeModel();
        }

        IModel model = db.GetService<IModelRuntimeInitializer>().Initialize(recorded);
        return [.. model.GetRelationalModel().Tables.Select(table => (table.Name, table.Columns.Select(column => column.Name).ToArray()))];
    }

    private static async ValueTask VerifyCurrentAsync(EpicDbContext db, CancellationToken cancellationToken)
    {
        var applied = await SqliteSchemaValidationService.ReadHistoryAsync((SqliteConnection)db.Database.GetDbConnection(), cancellationToken);
        if (!applied.SequenceEqual(db.Database.GetMigrations()))
        {
            throw new SqliteSchemaException();
        }

        if (db.Database.HasPendingModelChanges())
        {
            throw new InvalidOperationException("The Epic database model has changes without an EF migration.");
        }

        await SqliteSchemaValidationService.VerifyColumnsAsync(db, null, cancellationToken);
    }

}
