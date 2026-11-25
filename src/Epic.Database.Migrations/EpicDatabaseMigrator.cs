using System.Globalization;
using System.Text.Json;
using Epic.Database.Migrations.Migrations;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Database.Migrations;

/// <summary>
/// Owns schema changes for the shared SQLite file.
/// </summary>
public static class EpicDatabaseMigrator
{
    // EF rebuilds these tables from the recorded target model, which omits any unrecognized columns.
    private static readonly HashSet<string> s_reviewsUtcRebuiltTables = new(StringComparer.Ordinal)
    {
        "FlagDecisions", "Flags", "FindingNotes", "FindingRegistrationReceipts", "Findings", "PullRequests",
    };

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
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            await db.Database.OpenConnectionAsync(deadline.Token);
            var migrations = db.Database.GetMigrations().ToArray();
            var applied = await SqliteSchemaValidationService.ReadHistoryAsync(connection, deadline.Token);
            if (applied.Length == 0 || applied.SequenceEqual(s_supersededHistory))
            {
                applied = await EnsureBaselineAsync(db, migrations[0], deadline.Token);
            }

            if (applied.Length > migrations.Length || !applied.SequenceEqual(migrations.Take(applied.Length)))
            {
                throw new SqliteSchemaException();
            }

            int utcUpgradeIndex = Array.IndexOf(migrations, _20261119120319_StoreReviewTimesInUtc.Id);
            if (utcUpgradeIndex >= applied.Length)
            {
                await ApplyReviewsUtcUpgradeAsync(db, migrations, utcUpgradeIndex, deadline.Token);
                applied = await SqliteSchemaValidationService.ReadHistoryAsync(connection, deadline.Token);
            }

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

    private static async Task ApplyReviewsUtcUpgradeAsync(EpicDbContext db, string[] migrations, int upgradeIndex, CancellationToken cancellationToken)
    {
        string id = migrations[upgradeIndex];
        string provider = db.Database.ProviderName!;
        IMigrationsAssembly assembly = db.GetService<IMigrationsAssembly>();
        Migration migration = assembly.CreateMigration(assembly.Migrations[id], provider);
        var builder = new MigrationBuilder(provider);
        _20261119120319_StoreReviewTimesInUtc.ConvertLegacyTimestamps(builder);
        _20261119120319_StoreReviewTimesInUtc.BuildAtomicUpgrade(builder);
        IReadOnlyList<MigrationCommand> commands = db.GetService<IMigrationsSqlGenerator>().Generate(builder.Operations, ReadMigrationModel(db, migration));
        // The SQLite provider emits these around DROP/RENAME. Any other suppression requires a fresh safety review.
        if (!commands.Where(command => command.TransactionSuppressed).Select(command => command.CommandText.Trim())
            .SequenceEqual(["PRAGMA foreign_keys = 0;", "PRAGMA foreign_keys = 1;"]))
        {
            throw new InvalidOperationException("The SQLite provider generated unexpected transaction boundaries for the Reviews UTC migration.");
        }

        // PRAGMA foreign_keys cannot be changed inside a transaction. This connection belongs to schema preparation.
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        await using SqliteCommand foreignKeys = connection.CreateCommand();
        foreignKeys.CommandText = "PRAGMA foreign_keys;";
        if (!Equals(await foreignKeys.ExecuteScalarAsync(cancellationToken), 1L))
        {
            throw new InvalidOperationException("The schema preparation connection must start with foreign keys enabled.");
        }

        try
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = 0;", cancellationToken);
            if (!Equals(await foreignKeys.ExecuteScalarAsync(cancellationToken), 0L))
            {
                throw new InvalidOperationException("Could not suspend foreign keys on the schema preparation connection.");
            }

            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            string[] applied = [.. await db.Database.GetAppliedMigrationsAsync(cancellationToken)];
            if (applied.Length < upgradeIndex || !applied.SequenceEqual(migrations.Take(applied.Length)))
            {
                throw new SqliteSchemaException();
            }

            if (applied.Length > upgradeIndex)
            {
                return; // Another preparer completed this upgrade while we waited for the writer.
            }

            var writer = (SqliteTransaction)transaction.GetDbTransaction();
            await SqliteSchemaValidationService.VerifyProjectionAsync(
                connection, ReadSchemaAfter(db, migrations[upgradeIndex - 1]), cancellationToken, writer, s_reviewsUtcRebuiltTables);

            // Read legacy text like the SQLite DateTimeOffset reader, including Z and numeric offsets.
            const string convertTimestamp = _20261119120319_StoreReviewTimesInUtc.LegacyUtcTicksFunction;
            connection.CreateFunction<string, long>(convertTimestamp, static value =>
                DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset timestamp)
                    ? timestamp.UtcTicks
                    : throw new FormatException("A legacy Reviews timestamp could not be read."));
            try
            {
                foreach (MigrationCommand command in commands.Where(command => !command.TransactionSuppressed))
                {
                    await db.Database.ExecuteSqlRawAsync(command.CommandText, cancellationToken);
                }
            }
            finally
            {
                connection.CreateFunction<string, long>(convertTimestamp, null);
            }

            // Verify the target of this migration, not the latest model on branches with later migrations.
            await SqliteSchemaValidationService.VerifyProjectionAsync(connection, ReadSchemaAfter(db, id), cancellationToken, writer);

            // Verify the rebuilt graph before announcing this migration in history, not after committing it.
            if (await db.Database.SqlQueryRaw<int>("SELECT 1 AS Value FROM pragma_foreign_key_check").AnyAsync(cancellationToken))
            {
                throw new SqliteSchemaException("The Reviews UTC migration would leave invalid foreign keys.");
            }

            string insertHistory = db.GetService<IHistoryRepository>().GetInsertScript(new HistoryRow(id, ProductInfo.GetVersion()));
            await db.Database.ExecuteSqlRawAsync(insertHistory, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            // Disposal in the try rolls back on failure before restoring this connection's policy.
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = 1;", CancellationToken.None);
        }
    }

    private static async Task<string[]> EnsureBaselineAsync(EpicDbContext db, string baseline, CancellationToken cancellationToken)
    {
        // Check and advance history under the same SQLite writer lock. A concurrent preparer may already
        // have upgraded past the baseline; targeting an old migration through EF would then try to downgrade.
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var writer = (SqliteTransaction)transaction.GetDbTransaction();
        string[] applied = await SqliteSchemaValidationService.ReadHistoryAsync(writer, cancellationToken);
        IHistoryRepository history = db.GetService<IHistoryRepository>();

        if (applied.SequenceEqual(s_supersededHistory))
        {
            // Adopt only a database that physically has the schema recorded by the consolidated baseline.
            await SqliteSchemaValidationService.VerifyProjectionAsync(
                writer.Connection!, ReadSchemaAfter(db, baseline), cancellationToken, writer, s_reviewsUtcRebuiltTables);
            await db.Database.ExecuteSqlAsync(
                $"""DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId" IN (SELECT value FROM json_each({JsonSerializer.Serialize(s_supersededHistory)}));""",
                cancellationToken);
        }
        else if (applied.Length == 0)
        {
            IMigrationsAssembly assembly = db.GetService<IMigrationsAssembly>();
            Migration migration = assembly.CreateMigration(assembly.Migrations[baseline], db.Database.ProviderName!);
            IReadOnlyList<MigrationCommand> commands = db.GetService<IMigrationsSqlGenerator>().Generate(migration.UpOperations, ReadMigrationModel(db, migration));
            if (commands.Any(command => command.TransactionSuppressed))
            {
                throw new InvalidOperationException("The SQLite provider generated unexpected transaction boundaries for the Epic baseline.");
            }

            await db.Database.ExecuteSqlRawAsync(history.GetCreateIfNotExistsScript(), cancellationToken);
            foreach (MigrationCommand command in commands)
            {
                await db.Database.ExecuteSqlRawAsync(command.CommandText, cancellationToken);
            }
        }
        else
        {
            return applied;
        }

        string insertHistory = history.GetInsertScript(new HistoryRow(baseline, ProductInfo.GetVersion()));
        await db.Database.ExecuteSqlRawAsync(insertHistory, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return [baseline];
    }

    /// <summary>
    /// Lists the tables and columns a migration leaves behind, read from the model the migration itself recorded.
    /// </summary>
    private static (string Table, string[] Columns)[] ReadSchemaAfter(EpicDbContext db, string migrationId)
    {
        IMigrationsAssembly assembly = db.GetService<IMigrationsAssembly>();
        Migration migration = assembly.CreateMigration(assembly.Migrations[migrationId], db.Database.ProviderName!);
        return [.. ReadMigrationModel(db, migration).GetRelationalModel().Tables.Select(table => (table.Name, table.Columns.Select(column => column.Name).ToArray()))];
    }

    private static IModel ReadMigrationModel(EpicDbContext db, Migration migration)
    {
        IModel recorded = migration.TargetModel;
        if (recorded is IMutableModel mutable)
        {
            recorded = mutable.FinalizeModel();
        }

        return db.GetService<IModelRuntimeInitializer>().Initialize(recorded);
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
