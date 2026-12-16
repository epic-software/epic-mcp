using System.Globalization;
using System.Text.Json;
using Epic.Database.Migrations.Migrations;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Database.Migrations;

/// <summary>
/// Owns schema changes for the shared SQLite file.
/// </summary>
public static class EpicDatabaseMigrator
{
    private const string Baseline = "20261114183144_ConsolidatedBaseline";
    private const string LegacyIssue = "20261116212904_AddFindingIssuePublications";
    private const string Issue = "20261119120320_AddFindingIssuePublications";
    private const string Utc = _20261119120319_StoreReviewTimesInUtc.Id;

    // EF rebuilds these tables from the recorded target model, which omits any unrecognized columns.
    private static readonly HashSet<string> s_reviewsUtcRebuiltTables = new(StringComparer.Ordinal)
    {
        "FlagDecisions", "Flags", "FindingNotes", "FindingRegistrationReceipts", "Findings", "PullRequests",
    };

    private static readonly HashSet<string> s_workspaceIdentityRebuiltTables = new(StringComparer.Ordinal)
    {
        "IndexDossiers", "IndexDossierRevisions", "IndexRecordings"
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await ApplyAsync(db, cancellationToken, timeout.Token);
    }

    /// <summary>
    /// Keeps the preparation deadline separate from caller cancellation so an admitted Index rebuild can finish.
    /// </summary>
    internal static async ValueTask ApplyAsync(EpicDbContext db, CancellationToken cancellationToken, CancellationToken preparationTimeout)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        EpicDatabase.CreatePrivateFile(connection.DataSource);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, preparationTimeout);
        CancellationToken preparationToken = deadline.Token;
        try
        {
            await db.Database.OpenConnectionAsync(deadline.Token);
            var migrations = db.Database.GetMigrations().ToArray();
            var applied = await SqliteSchemaValidationService.ReadHistoryAsync(connection, deadline.Token);
            if (applied.Length == 0 || applied.SequenceEqual(s_supersededHistory))
            {
                applied = await EnsureBaselineAsync(db, migrations[0], deadline.Token);
            }

            bool legacyBeforeUtc = applied is [Baseline, LegacyIssue];
            if (applied is [Baseline, LegacyIssue, Utc])
            {
                await AdoptCompletedIssuePreviewAsync(db, migrations, deadline.Token);
                applied = await SqliteSchemaValidationService.ReadHistoryAsync(connection, deadline.Token);
            }

            if (!legacyBeforeUtc && !IsPrefix(applied, migrations))
            {
                throw new SqliteSchemaException();
            }

            int utcUpgradeIndex = Array.IndexOf(migrations, Utc);
            if (legacyBeforeUtc || utcUpgradeIndex >= applied.Length)
            {
                await ApplyReviewsUtcUpgradeAsync(db, migrations, utcUpgradeIndex, deadline.Token);
                applied = await SqliteSchemaValidationService.ReadHistoryAsync(connection, deadline.Token);
            }

            int workspaceUpgradeIndex = Array.IndexOf(migrations, ScopeCallerIdentitiesToWorkspaces.Id);
            if (applied.Length <= workspaceUpgradeIndex)
            {
                await ApplyWorkspaceIdentityUpgradeAsync(db, migrations, workspaceUpgradeIndex, deadline.Token);
                applied = await SqliteSchemaValidationService.ReadHistoryAsync(connection, deadline.Token);
            }

            int indexUtcUpgradeIndex = Array.IndexOf(migrations, _20261207024823_StoreIndexTimesInUtc.Id);
            if (applied.Length <= indexUtcUpgradeIndex)
            {
                await ApplyIndexUtcUpgradeAsync(db, migrations, indexUtcUpgradeIndex, preparationToken, cancellationToken);
                // A slow rebuild can commit successfully after the admission deadline.
                preparationToken = cancellationToken;
                applied = await SqliteSchemaValidationService.ReadHistoryAsync(connection, preparationToken);
            }

            int deletionUpgradeIndex = Array.IndexOf(migrations, HardenWorkspaceDeletion.Id);
            if (applied.Length <= deletionUpgradeIndex)
            {
                await ApplyWorkspaceDeletionUpgradeAsync(db, migrations, deletionUpgradeIndex, preparationToken, cancellationToken);
                preparationToken = cancellationToken;
                applied = await SqliteSchemaValidationService.ReadHistoryAsync(connection, preparationToken);
            }

            if (applied.Length < migrations.Length)
            {
                await db.Database.MigrateAsync(preparationToken);
            }

            await VerifyCurrentAsync(db, preparationToken);

            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode;";
            if (!Equals(await command.ExecuteScalarAsync(preparationToken), "wal"))
            {
                command.CommandText = "PRAGMA journal_mode=WAL;";
                if (!Equals(await command.ExecuteScalarAsync(preparationToken), "wal"))
                {
                    throw new InvalidOperationException("Epic could not enable SQLite WAL mode.");
                }
            }
        }
        catch (OperationCanceledException) when (preparationTimeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Epic database preparation timed out. Check for active writers or an abandoned EF migration lock.");
        }
    }

    /// <summary>
    /// Advances the Reviews timestamps and adopts the old issue preview inside the same writer transaction.
    /// </summary>
    internal static Task ApplyReviewsUtcUpgradeAsync(EpicDbContext db, string[] migrations, int upgradeIndex, CancellationToken cancellationToken)
    {
        const string migrationName = "Reviews UTC";
        string id = migrations[upgradeIndex];
        IReadOnlyList<MigrationCommand> commands = BuildRebuildCommands(db, id, migrationName, builder =>
        {
            _20261119120319_StoreReviewTimesInUtc.ConvertLegacyTimestamps(builder);
            _20261119120319_StoreReviewTimesInUtc.BuildAtomicUpgrade(builder);
        });

        return InRebuildTransactionAsync(db, ApplyAsync, cancellationToken, cancellationToken);

        async Task<bool> ApplyAsync(SqliteTransaction writer)
        {
            string[] applied = [.. await db.Database.GetAppliedMigrationsAsync(cancellationToken)];
            bool legacyBeforeUtc = applied is [Baseline, LegacyIssue];
            if (legacyBeforeUtc)
            {
                await VerifyIssuePreviewAsync(db, Baseline, cancellationToken);
            }
            else if (!NeedsRebuild(applied, migrations, upgradeIndex))
            {
                return false;
            }

            var connection = (SqliteConnection)db.Database.GetDbConnection();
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
                await ExecuteRebuildCommandsAsync(db, commands, cancellationToken);
            }
            finally
            {
                connection.CreateFunction<string, long>(convertTimestamp, null);
            }

            await VerifyAndRecordRebuildAsync(db, writer, id, migrationName, cancellationToken);
            if (legacyBeforeUtc)
            {
                await RelabelIssuePreviewAsync(db, cancellationToken);
            }

            return true;
        }
    }

    /// <summary>
    /// Advances to workspace-scoped identities without targeting an older schema from a stale history read.
    /// </summary>
    internal static async Task ApplyWorkspaceIdentityUpgradeAsync(EpicDbContext db, string[] migrations, int upgradeIndex,
        CancellationToken cancellationToken)
    {
        const string migrationName = "workspace identity";
        string id = migrations[upgradeIndex];
        IReadOnlyList<MigrationCommand> commands = BuildRebuildCommands(db, id, migrationName, ScopeCallerIdentitiesToWorkspaces.BuildAtomicUpgrade);
        await InRebuildTransactionAsync(db, ApplyAsync, cancellationToken, cancellationToken);

        async Task<bool> ApplyAsync(SqliteTransaction writer)
        {
            string[] applied = await SqliteSchemaValidationService.ReadHistoryAsync(writer, cancellationToken);
            if (!IsPrefix(applied, migrations))
            {
                throw new SqliteSchemaException();
            }

            // Prerequisites and the rebuild share the writer lock so a stale preparer can only move forward.
            if (applied.Length > upgradeIndex)
            {
                return false;
            }

            await ApplyForwardMigrationsAsync(db, migrations[applied.Length..upgradeIndex], cancellationToken);
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            await SqliteSchemaValidationService.VerifyProjectionAsync(
                connection, ReadSchemaAfter(db, migrations[upgradeIndex - 1]), cancellationToken, writer, s_workspaceIdentityRebuiltTables);
            await ExecuteRebuildCommandsAsync(db, commands, cancellationToken);
            await VerifyAndRecordRebuildAsync(db, writer, id, migrationName, cancellationToken);
            return true;
        }
    }

    /// <summary>
    /// Advances the Index timestamp schema while preserving the original values and references.
    /// </summary>
    internal static Task ApplyIndexUtcUpgradeAsync(EpicDbContext db, string[] migrations, int upgradeIndex,
        CancellationToken admissionToken, CancellationToken cancellationToken)
    {
        const string migrationName = "Index UTC";
        string id = migrations[upgradeIndex];
        IReadOnlyList<MigrationCommand> commands = BuildRebuildCommands(db, id, migrationName, _20261207024823_StoreIndexTimesInUtc.BuildAtomicUpgrade);
        return InRebuildTransactionAsync(db, ApplyAsync, admissionToken, cancellationToken);

        async Task<bool> ApplyAsync(SqliteTransaction writer)
        {
            string[] applied = await SqliteSchemaValidationService.ReadHistoryAsync(writer, cancellationToken);
            if (!NeedsRebuild(applied, migrations, upgradeIndex))
            {
                return false;
            }

            string previous = migrations[upgradeIndex - 1];
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            await SqliteSchemaValidationService.VerifyProjectionAsync(connection, ReadSchemaAfter(db, previous), cancellationToken, writer,
                IndexTimestampUpgrade.RebuiltTables);
            IRelationalModel source = ReadModelAfter(db, previous);
            IReadOnlyList<MigrationOperation> expected = db.GetService<IMigrationsModelDiffer>().GetDifferences(null, source);
            IReadOnlyList<MigrationCommand> sourceCommands = db.GetService<IMigrationsSqlGenerator>().Generate(expected, source.Model);
            IndexTimestampUpgrade.VerifySourceObjects(writer, sourceCommands, cancellationToken);

            long[] before = IndexTimestampUpgrade.ReadCounts(writer, cancellationToken);
            IndexTimestampUpgrade.ConvertTimestamps(writer, cancellationToken);
            await ExecuteRebuildCommandsAsync(db, commands, cancellationToken);
            if (!before.SequenceEqual(IndexTimestampUpgrade.ReadCounts(writer, cancellationToken)))
            {
                throw new SqliteSchemaException("The Index UTC migration changed the number of retained revisions.");
            }

            await VerifyAndRecordRebuildAsync(db, writer, id, migrationName, cancellationToken);
            return true;
        }
    }

    private static Task ApplyWorkspaceDeletionUpgradeAsync(EpicDbContext db, string[] migrations, int index,
        CancellationToken admissionToken, CancellationToken cancellationToken)
    {
        const string migrationName = "workspace deletion";
        IReadOnlyList<MigrationCommand> commands = BuildRebuildCommands(db, migrations[index], migrationName,
            HardenWorkspaceDeletion.BuildAtomicUpgrade);
        return InRebuildTransactionAsync(db, ApplyAsync, admissionToken, cancellationToken);

        async Task<bool> ApplyAsync(SqliteTransaction writer)
        {
            string[] applied = await SqliteSchemaValidationService.ReadHistoryAsync(writer, cancellationToken);
            if (!IsPrefix(applied, migrations))
            {
                throw new SqliteSchemaException();
            }

            if (applied.Length > index)
            {
                return false;
            }

            var connection = (SqliteConnection)db.Database.GetDbConnection();
            DesignerNameKeyUpgrade.Register(connection);
            try
            {
                await ApplyForwardMigrationsAsync(db, migrations[applied.Length..index], cancellationToken, allowOwnershipRebuild: true);
            }
            finally
            {
                DesignerNameKeyUpgrade.Remove(connection);
            }

            await ExecuteRebuildCommandsAsync(db, commands, cancellationToken);
            await VerifyAndRecordRebuildAsync(db, writer, migrations[index], migrationName, cancellationToken);
            await ApplyForwardMigrationsAsync(db, [InstallWorkspaceDeletionGuards.Id], cancellationToken);
            return true;
        }
    }

    private static async Task ApplyForwardMigrationsAsync(EpicDbContext db, string[] pending, CancellationToken cancellationToken,
        bool allowOwnershipRebuild = false)
    {
        IMigrationsAssembly assembly = db.GetService<IMigrationsAssembly>();
        IMigrationsSqlGenerator generator = db.GetService<IMigrationsSqlGenerator>();
        IHistoryRepository history = db.GetService<IHistoryRepository>();
        foreach (string id in pending)
        {
            Migration migration = assembly.CreateMigration(assembly.Migrations[id], db.Database.ProviderName!);
            IReadOnlyList<MigrationCommand> commands = generator.Generate(migration.UpOperations, ReadMigrationModel(db, migration));
            if (commands.Any(command => command.TransactionSuppressed)
                && !(allowOwnershipRebuild && id == "20261208120713_OwnWorkspaceRepositories" && HasSqliteRebuildBoundaries(commands)))
            {
                throw new InvalidOperationException($"The prerequisite migration {id} needs its own schema preparation policy.");
            }

            await ExecuteRebuildCommandsAsync(db, commands, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(id, ProductInfo.GetVersion())), cancellationToken);
        }
    }

    private static IReadOnlyList<MigrationCommand> BuildRebuildCommands(EpicDbContext db, string id, string name, Action<MigrationBuilder> build)
    {
        string provider = db.Database.ProviderName!;
        IMigrationsAssembly assembly = db.GetService<IMigrationsAssembly>();
        Migration migration = assembly.CreateMigration(assembly.Migrations[id], provider);
        var builder = new MigrationBuilder(provider);
        build(builder);
        IReadOnlyList<MigrationCommand> commands = db.GetService<IMigrationsSqlGenerator>().Generate(builder.Operations, ReadMigrationModel(db, migration));
        // The SQLite provider emits these around DROP/RENAME. Any other suppression requires a fresh safety review.
        if (!HasSqliteRebuildBoundaries(commands))
        {
            throw new InvalidOperationException($"The SQLite provider generated unexpected transaction boundaries for the {name} migration.");
        }

        return commands;
    }

    private static bool HasSqliteRebuildBoundaries(IReadOnlyList<MigrationCommand> commands) =>
        commands.Where(command => command.TransactionSuppressed).Select(command => command.CommandText.Trim())
            .SequenceEqual(["PRAGMA foreign_keys = 0;", "PRAGMA foreign_keys = 1;"]);

    private static async Task InRebuildTransactionAsync(EpicDbContext db, Func<SqliteTransaction, Task<bool>> apply,
        CancellationToken admissionToken, CancellationToken cancellationToken)
    {
        // PRAGMA foreign_keys cannot be changed inside a transaction. This connection belongs to schema preparation.
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        await using SqliteCommand foreignKeys = connection.CreateCommand();
        foreignKeys.CommandText = "PRAGMA foreign_keys;";
        if (!Equals(await foreignKeys.ExecuteScalarAsync(admissionToken), 1L))
        {
            throw new InvalidOperationException("The schema preparation connection must start with foreign keys enabled.");
        }

        try
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = 0;", admissionToken);
            if (!Equals(await foreignKeys.ExecuteScalarAsync(admissionToken), 0L))
            {
                throw new InvalidOperationException("Could not suspend foreign keys on the schema preparation connection.");
            }

            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(admissionToken);
            admissionToken.ThrowIfCancellationRequested();
            if (await apply((SqliteTransaction)transaction.GetDbTransaction()))
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        finally
        {
            // Disposal in the try rolls back on failure before restoring this connection's policy.
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = 1;", CancellationToken.None);
        }
    }

    private static bool NeedsRebuild(string[] applied, string[] migrations, int upgradeIndex)
    {
        if (applied.Length < upgradeIndex || !IsPrefix(applied, migrations))
        {
            throw new SqliteSchemaException();
        }

        // Another preparer may have completed the upgrade while this connection waited for the writer.
        return applied.Length == upgradeIndex;
    }

    private static async Task ExecuteRebuildCommandsAsync(EpicDbContext db, IReadOnlyList<MigrationCommand> commands, CancellationToken cancellationToken)
    {
        foreach (MigrationCommand command in commands.Where(command => !command.TransactionSuppressed))
        {
            await db.Database.ExecuteSqlRawAsync(command.CommandText, cancellationToken);
        }
    }

    private static async Task VerifyAndRecordRebuildAsync(EpicDbContext db, SqliteTransaction writer, string id, string name,
        CancellationToken cancellationToken)
    {
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        // Validate the target of this migration and its rebuilt graph before recording it in history.
        await SqliteSchemaValidationService.VerifyProjectionAsync(connection, ReadSchemaAfter(db, id), cancellationToken, writer);
        if (await db.Database.SqlQueryRaw<int>("SELECT 1 AS Value FROM pragma_foreign_key_check").AnyAsync(cancellationToken))
        {
            throw new SqliteSchemaException($"The {name} migration would leave invalid foreign keys.");
        }

        string insertHistory = db.GetService<IHistoryRepository>().GetInsertScript(new HistoryRow(id, ProductInfo.GetVersion()));
        await db.Database.ExecuteSqlRawAsync(insertHistory, cancellationToken);
    }

    private static bool IsPrefix(string[] applied, string[] migrations) =>
        applied.Length <= migrations.Length && applied.SequenceEqual(migrations.Take(applied.Length));

    private static async Task AdoptCompletedIssuePreviewAsync(EpicDbContext db, string[] migrations, CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        string[] applied = [.. await db.Database.GetAppliedMigrationsAsync(cancellationToken)];
        if (IsPrefix(applied, migrations))
        {
            return; // Another preparer already adopted this preview.
        }

        if (applied is not [Baseline, LegacyIssue, Utc])
        {
            throw new SqliteSchemaException();
        }

        await VerifyIssuePreviewAsync(db, Utc, cancellationToken);
        await RelabelIssuePreviewAsync(db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task VerifyIssuePreviewAsync(EpicDbContext db, string expectedBase, CancellationToken cancellationToken)
    {
        // Only adopt the exact preview table and its two indexes; a receipt-free or lookalike table is not inferred.
        var builder = new MigrationBuilder(db.Database.ProviderName!);
        _20261119120320_AddFindingIssuePublications.BuildIssueTable(builder);
        string[] expected = [.. db.GetService<IMigrationsSqlGenerator>().Generate(builder.Operations)
            .Select(command => NormalizeDefinition(command.CommandText)).Order(StringComparer.Ordinal)];
        string[] actual = [.. (await db.Database.SqlQueryRaw<string>("""
            SELECT sql AS Value FROM sqlite_schema WHERE tbl_name = 'FindingIssuePublications' AND sql IS NOT NULL
            """).ToListAsync(cancellationToken)).Select(NormalizeDefinition).Order(StringComparer.Ordinal)];
        if (!expected.SequenceEqual(actual))
        {
            throw new SqliteSchemaException("The old issue migration history does not match its stored table.");
        }

        var present = (await db.Database.SqlQueryRaw<string>("""
            SELECT s.name || ':' || c.name AS Value FROM sqlite_schema s, pragma_table_xinfo(s.name) c WHERE s.type = 'table'
            """).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        if (ReadSchemaAfter(db, expectedBase).Any(table => table.Columns.Any(column => !present.Contains(table.Table + ":" + column)))
            || await db.Database.SqlQueryRaw<int>("SELECT 1 AS Value FROM pragma_foreign_key_check").AnyAsync(cancellationToken))
        {
            throw new SqliteSchemaException("The old issue migration history does not match its base schema and foreign keys.");
        }
    }

    private static string NormalizeDefinition(string sql) =>
        sql.Replace("\r\n", "\n", StringComparison.Ordinal).Trim().TrimEnd(';');

    private static async Task RelabelIssuePreviewAsync(EpicDbContext db, CancellationToken cancellationToken)
    {
        int updated = await db.Database.ExecuteSqlAsync(
            $"UPDATE __EFMigrationsHistory SET MigrationId = {Issue} WHERE MigrationId = {LegacyIssue}", cancellationToken);
        if (updated != 1)
        {
            throw new SqliteSchemaException();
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
            await VerifyRetainedBaselineIndexesAsync(db, baseline, writer, cancellationToken);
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
    private static (string Table, string[] Columns)[] ReadSchemaAfter(EpicDbContext db, string migrationId) =>
        [.. ReadModelAfter(db, migrationId).Tables.Select(table => (table.Name, table.Columns.Select(column => column.Name).ToArray()))];

    private static IRelationalModel ReadModelAfter(EpicDbContext db, string migrationId)
    {
        IMigrationsAssembly assembly = db.GetService<IMigrationsAssembly>();
        Migration migration = assembly.CreateMigration(assembly.Migrations[migrationId], db.Database.ProviderName!);
        return ReadMigrationModel(db, migration).GetRelationalModel();
    }

    private static async Task VerifyRetainedBaselineIndexesAsync(EpicDbContext db, string baseline, SqliteTransaction writer,
        CancellationToken cancellationToken)
    {
        IRelationalModel model = ReadModelAfter(db, baseline);
        await using SqliteCommand command = writer.Connection!.CreateCommand();
        command.Transaction = writer;
        command.CommandText = """
            SELECT i.name, c.name, c.coll
            FROM pragma_index_list($table) i, pragma_index_xinfo(i.name) c
            WHERE i."unique" = 1 AND i.partial = 0 AND c."key" = 1
            ORDER BY i.name, c.seqno
            """;
        SqliteParameter tableName = command.Parameters.Add("$table", SqliteType.Text);
        foreach (ITable table in model.Tables.Where(table => !s_reviewsUtcRebuiltTables.Contains(table.Name)))
        {
            ITableIndex[] required = table.Indexes.Where(index => index.IsUnique).ToArray();
            if (required.Length == 0)
            {
                continue;
            }

            tableName.Value = table.Name;
            var keysByIndex = new Dictionary<string, List<(string? Column, string Collation)>>(StringComparer.Ordinal);
            await using (SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    string name = reader.GetString(0);
                    if (!keysByIndex.TryGetValue(name, out List<(string? Column, string Collation)>? keys))
                    {
                        keys = [];
                        keysByIndex.Add(name, keys);
                    }

                    keys.Add((reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetString(2).ToUpperInvariant()));
                }
            }

            // Forward migrations do not address these retained unique indexes by name.
            foreach (ITableIndex index in required)
            {
                (string? Column, string Collation)[] expected = index.Columns.Select(column => (Column: (string?)column.Name,
                    Collation: (column.Collation ?? "BINARY").ToUpperInvariant())).ToArray();
                if (!keysByIndex.Values.Any(keys => keys.SequenceEqual(expected)))
                {
                    throw new SqliteSchemaException($"Missing or incompatible unique database index {table.Name}.{index.Name}.");
                }
            }
        }
    }

    internal static IModel ReadMigrationModel(EpicDbContext db, Migration migration)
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
