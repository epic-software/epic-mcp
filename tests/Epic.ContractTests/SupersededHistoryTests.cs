using System.Data.Common;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Flag;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.ContractTests;

/// <summary>
/// Pins migration lineage and retained data across real SQLite upgrades and refused downgrades.
/// </summary>
[Trait("Requirement", "database-schema-lineage")]
public sealed class SupersededHistoryTests
{
    private const string FlagSourcePredecessor = "20261129154506_AddScenarioPlacementAndRelationshipVersion";
    private const string FlagSourceMigration = "20261201192801_AddFlagSource";
    private const string FlagHostedSourceMigration = "20261203052522_AddFlagHostedSource";
    private static readonly DateTimeOffset s_legacyRaisedAt = new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero).AddTicks(1234567);
    private static readonly RegisterFlag s_legacyFlag = new("legacy-flag", CatalogSeed.Workspace, CatalogSeed.Repository, "Concern",
        "A retained consequence.", "Raiser", "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207", new EvidencePayload(), Branch: "topic");

    // The history recorded by the last build before the consolidation, stated here independently of the migrator.
    private static readonly string[] s_superseded =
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
    /// Lets an up-to-date database from the earlier history continue without losing what it holds.
    /// </summary>
    [Fact]
    public async Task Prepare_DatabaseAtTheEndOfTheSupersededHistory_AdoptsTheBaselineAndKeepsData()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await MigrateToBaselineAsync(db);
        string workspace = Guid.NewGuid().ToString("D");
        db.InsertWorkspace(workspace, WorkspaceCatalogScope.OrganizationId.ToString("D"), "retained", "Retained workspace");
        await RecordAsync(db, s_superseded);
        await Assert.ThrowsAsync<SqliteSchemaException>(async () =>
            await WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None));

        await EpicDatabaseMigrator.ApplyAsync(path);
        await EpicDatabaseMigrator.ApplyAsync(path);

        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        await WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None);
        Assert.Equal("Retained workspace", await db.Database.SqlQuery<string>(
            $"SELECT Name AS Value FROM Workspaces WHERE WorkspaceId = {workspace}").SingleAsync());
    }

    /// <summary>
    /// Keeps a database that never received the later superseded migrations from being treated as current.
    /// </summary>
    [Fact]
    public async Task Prepare_DatabaseBehindTheEndOfTheSupersededHistory_FailsAndLeavesItsHistoryIntact()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await MigrateToBaselineAsync(db);
        await RecordAsync(db, s_superseded[..^1]);

        SqliteSchemaException error = await Assert.ThrowsAsync<SqliteSchemaException>(() =>
            EpicDatabaseMigrator.ApplyAsync(path).AsTask());

        Assert.Contains("Unsupported Epic database schema", error.Message);
        Assert.Equal(s_superseded[..^1], await db.Database.GetAppliedMigrationsAsync());
    }

    /// <summary>
    /// Refuses to relabel a file whose tables do not match the schema the superseded history ended at.
    /// </summary>
    [Fact]
    public async Task Prepare_SupersededHistoryWithoutItsSchema_FailsBeforeChangingTheHistory()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE __EFMigrationsHistory (MigrationId TEXT PRIMARY KEY, ProductVersion TEXT NOT NULL);");
        await RecordAsync(db, s_superseded);

        await Assert.ThrowsAsync<SqliteSchemaException>(() => EpicDatabaseMigrator.ApplyAsync(path).AsTask());

        Assert.Equal(s_superseded, await db.Database.GetAppliedMigrationsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Prepare_AnotherPreparerWinsAfterHistoryRead_OnlyMovesForward(bool superseded)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "concurrent.db");
        if (superseded)
        {
            await using EpicDbContext legacy = EpicDbContextFactory.Create(path);
            await MigrateToBaselineAsync(legacy);
            await RecordAsync(legacy, s_superseded);
        }

        var competing = new PrepareBeforeFirstWrite(path);
        DbContextOptions<EpicDbContext> options = new DbContextOptionsBuilder<EpicDbContext>(EpicDbContextFactory.Options(path))
            .AddInterceptors(competing).Options;
        await using (var stale = new EpicDbContext(options))
        {
            await EpicDatabaseMigrator.ApplyAsync(stale, CancellationToken.None);
        }

        Assert.True(competing.Completed);
        await using EpicDbContext reopened = EpicDbContextFactory.Create(path);
        Assert.Equal(reopened.Database.GetMigrations(), await reopened.Database.GetAppliedMigrationsAsync());
        await AssertNoTemporaryTablesOrBrokenReferencesAsync(reopened);
    }

    /// <summary>
    /// Gives the file the schema the superseded history ended at: the baseline, without any later migration.
    /// </summary>
    private static Task MigrateToBaselineAsync(EpicDbContext db) =>
        db.GetService<IMigrator>().MigrateAsync(db.Database.GetMigrations().First());

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task ApplyAsync_LegacyTimestamps_KeepTheInstantAndSevenFractionalDigits()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "utc.db");
        await CreateLegacyReviewsAsync(path);

        await EpicDatabaseMigrator.ApplyAsync(path);

        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await AssertCurrentReviewsAsync(db);
    }

    [Theory, Trait("Requirement", "review-stored-formats")]
    [InlineData("2026-11-01T05:00:00.1234567Z", 1234567)]
    [InlineData("2026-11-01T05:00:00Z", 0)]
    public async Task ApplyAsync_LegacyZuluCreationTime_IsNotErased(string timestamp, int fractionalTicks)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "zulu.db");
        await CreateLegacyReviewsAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlAsync($"UPDATE PullRequests SET CreatedAtUtc = {timestamp};");
        long expected = new DateTime(2026, 11, 1, 5, 0, 0, DateTimeKind.Utc).AddTicks(fractionalTicks).Ticks;

        await EpicDatabaseMigrator.ApplyAsync(path);

        Assert.Equal(expected, await db.Database.SqlQueryRaw<long?>("SELECT CreatedAtUtc AS Value FROM PullRequests").SingleAsync());
        Assert.Null(await db.Database.SqlQueryRaw<long?>("SELECT ClosedAtUtc AS Value FROM PullRequests").SingleAsync());
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task ApplyAsync_UnreadableOptionalTimestamp_RejectsInsteadOfClearingIt()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "bad-timestamp.db");
        await CreateLegacyReviewsAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlRawAsync("UPDATE PullRequests SET ClosedAtUtc = 'not-a-timestamp';");

        SqliteException error = await Assert.ThrowsAsync<SqliteException>(() => EpicDatabaseMigrator.ApplyAsync(path).AsTask());
        Assert.Contains("A legacy Reviews timestamp could not be read.", error.Message, StringComparison.Ordinal);

        Assert.Equal(db.Database.GetMigrations().First(), Assert.Single(await db.Database.GetAppliedMigrationsAsync()));
        Assert.Equal("not-a-timestamp", await db.Database.SqlQueryRaw<string>("SELECT ClosedAtUtc AS Value FROM PullRequests").SingleAsync());
        Assert.Equal("1965-01-01 00:00:00+02:00", await db.Database.SqlQueryRaw<string>("SELECT CreatedAtUtc AS Value FROM PullRequests").SingleAsync());
        await AssertNoTemporaryTablesOrBrokenReferencesAsync(db);
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task ApplyAsync_UnrelatedSchemaDrift_LeavesTimestampsAndHistoryUnchanged()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "schema-drift.db");
        await CreateLegacyReviewsAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE SettingsDocuments RENAME TO UnexpectedSettingsDocuments;");

        await Assert.ThrowsAsync<SqliteSchemaException>(() => EpicDatabaseMigrator.ApplyAsync(path).AsTask());

        Assert.Equal(db.Database.GetMigrations().First(), Assert.Single(await db.Database.GetAppliedMigrationsAsync()));
        Assert.Equal("1965-01-01 00:00:00+02:00", await db.Database.SqlQueryRaw<string>("SELECT CreatedAtUtc AS Value FROM PullRequests").SingleAsync());
        Assert.Equal(638000000000000001L, await db.Database.SqlQueryRaw<long>("SELECT CreatedUtcTicks AS Value FROM Findings").SingleAsync());
        await AssertNoTemporaryTablesOrBrokenReferencesAsync(db);
    }

    [Theory, Trait("Requirement", "review-stored-formats")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplyAsync_ExtraColumnOnRebuiltTable_PreservesColumnValueAndHistory(bool superseded)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "extra-column.db");
        await CreateLegacyReviewsAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        if (superseded)
        {
            await RecordAsync(db, s_superseded);
        }

        string[] history = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE PullRequests ADD COLUMN ExtraValue TEXT;
            UPDATE PullRequests SET ExtraValue = 'keep me';
            """);

        SqliteSchemaException error = await Assert.ThrowsAsync<SqliteSchemaException>(() =>
            EpicDatabaseMigrator.ApplyAsync(path).AsTask());

        Assert.Contains("Unexpected database column PullRequests.ExtraValue.", error.Message, StringComparison.Ordinal);
        Assert.Equal(history, await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal("keep me", await db.Database.SqlQueryRaw<string>("SELECT ExtraValue AS Value FROM PullRequests").SingleAsync());
    }

    [Theory, Trait("Requirement", "review-stored-formats")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplyAsync_InterruptedAtFirstUtcCommit_ReopensAndConverges(bool afterCommit)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "interrupted.db");
        await CreateLegacyReviewsAsync(path);
        var interruption = new InterruptFirstUtcCommit(afterCommit);
        DbContextOptions<EpicDbContext> options = new DbContextOptionsBuilder<EpicDbContext>(EpicDbContextFactory.Options(path))
            .AddInterceptors(interruption, new ArmUtcInterruption(interruption)).Options;
        await using (var interrupted = new EpicDbContext(options))
        {
            await Assert.ThrowsAsync<InterruptedUpgradeException>(() => EpicDatabaseMigrator.ApplyAsync(interrupted, CancellationToken.None).AsTask());
            Assert.Equal(1, await interrupted.Database.SqlQueryRaw<int>("SELECT [foreign_keys] AS Value FROM pragma_foreign_keys").SingleAsync());
        }

        await using (EpicDbContext reopened = EpicDbContextFactory.Create(path))
        {
            if (afterCommit)
            {
                await AssertCurrentReviewsAsync(reopened, issueApplied: false);
            }
            else
            {
                Assert.Equal(reopened.Database.GetMigrations().First(), Assert.Single(await reopened.Database.GetAppliedMigrationsAsync()));
                Assert.Equal("2026-11-01 01:00:00.1234567-04:00", await reopened.Database.SqlQueryRaw<string>("SELECT ObservedAtUtc AS Value FROM PullRequests").SingleAsync());
                Assert.Equal(638000000000000001L, await reopened.Database.SqlQueryRaw<long>("SELECT CreatedUtcTicks AS Value FROM Findings").SingleAsync());
                await AssertNoTemporaryTablesOrBrokenReferencesAsync(reopened);
            }
        }

        await EpicDatabaseMigrator.ApplyAsync(path);
        await using EpicDbContext current = EpicDbContextFactory.Create(path);
        await AssertCurrentReviewsAsync(current);
    }

    /// <summary>
    /// Upgrading either legacy shape preserves its source and original raising time.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    [Trait("Requirement", "review-stored-formats"), Trait("Requirement", "flag-decision-provenance")]
    public async Task ApplyAsync_FlagFromBeforeHostedSourceMigration_PreservesSourceAndTime(bool recordedCommit)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "legacy-flag.db");
        CancellationToken token = TestContext.Current.CancellationToken;
        string startingMigration = recordedCommit ? FlagSourceMigration : FlagSourcePredecessor;
        await StageHistoricalFlagAsync(path, startingMigration, recordedCommit, hosted: null, token);

        await EpicDatabaseMigrator.ApplyAsync(path, token);

        var catalog = new SqliteWorkspaceCatalogQueryService(path);
        ReviewsUnitOfWork reviews = ReviewAdapters.UnitOfWork(path);
        var query = new SqliteReviewQueryService(reviews, catalog);
        FlagSummary summary = Assert.Single((await query.ReadAsync(new(CatalogSeed.Workspace), token)).Flags.Items);
        FlagReviewSource? expectedSource = recordedCommit ? new(s_legacyFlag.Branch, s_legacyFlag.Commit, CommitUrl: null) : null;
        Assert.Equal(expectedSource, summary.Source);
        Assert.Equal(s_legacyRaisedAt, summary.RaisedBy.RaisedAt);
        FlagDetail detail = Assert.IsType<FlagDetail>(await query.FindFlagAsync(CatalogSeed.Workspace, s_legacyFlag.FlagId, token));
        Assert.Equal(summary, detail.Summary);
        Assert.Equal("flag-legacy-flag", detail.Revision.Id);
        var flags = new SqliteFlagStorageService(reviews);
        RetainedFlag retained = Assert.IsType<RetainedFlag>(await flags.FindAsync(new(s_legacyFlag.FlagId), token));
        Assert.Equal(recordedCommit ? new FlagSource(s_legacyFlag.Branch, s_legacyFlag.Commit) : null, retained.Flag.Source);
    }

    /// <summary>
    /// A valid replay of either migrated shape returns its original receipt and source.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    [Trait("Requirement", "flag-decision-provenance")]
    public async Task RegisterAsync_UpgradedFlagWithMatchingEvidence_ReplaysOriginalRegistration(bool recordedCommit)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "replay.db");
        CancellationToken token = TestContext.Current.CancellationToken;
        await PrepareUpgradedFlagAsync(path, recordedCommit, token);
        var storage = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(path));
        var registrations = new FlagRegistrationService(storage, new SqliteWorkspaceCatalogQueryService(path), new FlagMigrationClock(),
            LocalOnlyHostedCommitVerifier.Instance);
        RegisterFlag retry = recordedCommit ? s_legacyFlag : s_legacyFlag with { Branch = null, Commit = new string('a', 40) };

        RegisteredFlag replay = await registrations.RegisterAsync(retry, token);

        Assert.Equal(new RegisteredFlag(s_legacyFlag.FlagId, "FLG-0001", "Raised", s_legacyFlag.Title, "Medium", "flag-legacy-flag"), replay);
        RetainedFlag retained = Assert.IsType<RetainedFlag>(await storage.FindAsync(new(s_legacyFlag.FlagId), token));
        Assert.Equal(recordedCommit ? new FlagSource(s_legacyFlag.Branch, s_legacyFlag.Commit) : null, retained.Flag.Source);
    }

    /// <summary>
    /// A legacy Flag without source still rejects a replay that changes its evidence.
    /// </summary>
    [Fact, Trait("Requirement", "flag-decision-provenance")]
    public async Task RegisterAsync_UpgradedFlagWithDifferentEvidence_ReportsConflict()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "conflict.db");
        CancellationToken token = TestContext.Current.CancellationToken;
        await PrepareUpgradedFlagAsync(path, recordedCommit: false, token);
        var storage = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(path));
        var registrations = new FlagRegistrationService(storage, new SqliteWorkspaceCatalogQueryService(path), new FlagMigrationClock(),
            LocalOnlyHostedCommitVerifier.Instance);
        RegisterFlag changed = s_legacyFlag with { ShortDescription = "A different consequence." };

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() => registrations.RegisterAsync(changed, token));

        Assert.Contains("different registration", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A verdict on either upgraded Flag shape retains its historical source.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    [Trait("Requirement", "flag-decision-provenance")]
    public async Task DecideAsync_UpgradedFlag_PreservesSourceOnDismissal(bool recordedCommit)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "decision.db");
        CancellationToken token = TestContext.Current.CancellationToken;
        await PrepareUpgradedFlagAsync(path, recordedCommit, token);
        var catalog = new SqliteWorkspaceCatalogQueryService(path);
        var storage = new SqliteFlagDecisionStorageService(ReviewAdapters.UnitOfWork(path), catalog);
        var decisions = new FlagDecisionService(storage, new FlagMigrationClock());

        FlagDecisionReceipt receipt = await decisions.DecideAsync(
            new(CatalogSeed.Workspace, s_legacyFlag.FlagId, "flag-legacy-flag", FlagVerdict.Dismissed, "Reviewer"), token);

        Assert.Equal(FlagVerdict.Dismissed, receipt.Verdict);
        Flag retained = await ReviewTestData.LoadFlagAsync(storage, CatalogSeed.Workspace, new(s_legacyFlag.FlagId), token);
        Assert.Equal(FlagState.Dismissed, retained.State);
        Assert.Equal(recordedCommit ? new FlagSource(s_legacyFlag.Branch, s_legacyFlag.Commit) : null, retained.Source);
        Assert.Equal(s_legacyRaisedAt, retained.RaisedAt);
    }

    /// <summary>
    /// Each partial source write is rejected by its SQLite constraint.
    /// </summary>
    [Theory, Trait("Requirement", "review-stored-formats")]
    [InlineData("UPDATE Flags SET SourceBranch = {0}", "topic", "CK_Flags_SourcePair")]
    [InlineData("UPDATE Flags SET SourceCommit = {0}", "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207", "CK_Flags_SourcePair")]
    [InlineData("UPDATE Flags SET SourceHostedRepositoryJson = {0}", "{}", "CK_Flags_HostedSourceCommit")]
    public async Task FlagSourceConstraints_PartialSourceUpdate_RejectsTheWrite(string statement, string value, string constraint)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "constraint.db");
        CancellationToken token = TestContext.Current.CancellationToken;
        await PrepareUpgradedFlagAsync(path, recordedCommit: false, token);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);

        SqliteException error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(statement, [value], token));

        Assert.Equal(275, error.SqliteExtendedErrorCode);
        Assert.Contains(constraint, error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Refusing the commit-source downgrade preserves the branch, SHA and full migration history.
    /// </summary>
    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task FlagSourceMigration_RefusedDowngrade_PreservesSourceAndHistory()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "flag-source.db");
        CancellationToken token = TestContext.Current.CancellationToken;
        await StageHistoricalFlagAsync(path, FlagSourceMigration, recordedCommit: true, hosted: null, token);

        await AssertDowngradePreservesSourceAsync(path, FlagSourceMigration, FlagSourcePredecessor,
            "The Flag source migration cannot be downgraded.", token);
    }

    /// <summary>
    /// Refusing the hosted-source downgrade also preserves the exact stored provider observation.
    /// </summary>
    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task FlagHostedSourceMigration_RefusedDowngrade_PreservesHostedSnapshotAndHistory()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "flag-hosted-source.db");
        CancellationToken token = TestContext.Current.CancellationToken;
        const string hosted = """{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/"}""";
        await StageHistoricalFlagAsync(path, FlagHostedSourceMigration, recordedCommit: true, hosted, token);

        await AssertDowngradePreservesSourceAsync(path, FlagHostedSourceMigration, FlagSourceMigration,
            "The hosted Flag source migration cannot be downgraded.", token);

        await using EpicDbContext reopened = EpicDbContextFactory.Create(path);
        Assert.Equal(hosted, await reopened.Database.SqlQueryRaw<string>("SELECT SourceHostedRepositoryJson AS Value FROM Flags").SingleAsync(token));
    }

    private static async Task AssertDowngradePreservesSourceAsync(string path, string migration, string predecessor, string message,
        CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        string[] history = [.. await db.Database.GetAppliedMigrationsAsync(cancellationToken)];
        Assert.Equal(migration, history[^1]);

        NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() =>
            db.GetService<IMigrator>().MigrateAsync(predecessor, cancellationToken));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
        await using EpicDbContext reopened = EpicDbContextFactory.Create(path);
        Assert.Equal(history, await reopened.Database.GetAppliedMigrationsAsync(cancellationToken));
        Assert.Equal(s_legacyFlag.Branch, await reopened.Database.SqlQueryRaw<string>("SELECT SourceBranch AS Value FROM Flags").SingleAsync(cancellationToken));
        Assert.Equal(s_legacyFlag.Commit, await reopened.Database.SqlQueryRaw<string>("SELECT SourceCommit AS Value FROM Flags").SingleAsync(cancellationToken));
    }

    private static async Task PrepareUpgradedFlagAsync(string path, bool recordedCommit, CancellationToken cancellationToken)
    {
        await StageHistoricalFlagAsync(path, recordedCommit ? FlagSourceMigration : FlagSourcePredecessor, recordedCommit, hosted: null, cancellationToken);
        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);
    }

    private static async Task StageHistoricalFlagAsync(string path, string migration, bool recordedCommit, string? hosted,
        CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        string[] migrations = [.. db.Database.GetMigrations()];
        await MigrateToBaselineAsync(db);
        await db.Database.OpenConnectionAsync(cancellationToken);
        await EpicDatabaseMigrator.ApplyReviewsUtcUpgradeAsync(db, migrations, 1, cancellationToken);
        await db.GetService<IMigrator>().MigrateAsync(migration, cancellationToken);
        Assert.Equal(migration, (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).Last());
        await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: cancellationToken);
        var catalog = new SqliteWorkspaceCatalogQueryService(path);
        RepositoryCheckout checkout = Assert.Single(catalog.ListRepositories(CatalogSeed.Workspace, cancellationToken: cancellationToken));
        Flag flag = s_legacyFlag.Raise(checkout.ShortName ?? checkout.RepositoryName, s_legacyRaisedAt);
        await SeedFlagRowAsync(db, ReviewAdapters.UnitOfWork(path), catalog, flag, cancellationToken);

        if (recordedCommit)
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE Flags SET SourceBranch = {s_legacyFlag.Branch}, SourceCommit = {s_legacyFlag.Commit} WHERE FlagId = {s_legacyFlag.FlagId}
                """, cancellationToken);
        }

        if (hosted is not null)
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE Flags SET SourceHostedRepositoryJson = {hosted} WHERE FlagId = {s_legacyFlag.FlagId}
                """, cancellationToken);
        }
    }

    private sealed class FlagMigrationClock : TimeProvider
    {
        /// <summary>
        /// Supplies a reproducible decision time after the fixture's historical raising instant.
        /// </summary>
        public override DateTimeOffset GetUtcNow() => s_legacyRaisedAt.AddHours(1);
    }

    private static async Task SeedFlagRowAsync(EpicDbContext db, ReviewsUnitOfWork reviews, SqliteWorkspaceCatalogQueryService catalog,
        Flag flag, CancellationToken cancellationToken)
    {
        // Use the stable revision writer, then insert the Flag with columns shared by the historical schemas.
        await ReviewTestData.RetainFindingAsync(new SqliteFindingStorageService(reviews, catalog),
            DomainFinding.CreateDirect(new("seed"), flag.Owner, flag.DraftContentRevision, flag.RaisedAt),
            CatalogSeed.Repository, "legacy-evidence", cancellationToken);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO Flags (FlagId, OwnerReference, State, RaisedBy, RaisedUtc, RepositoryId, RevisionId)
                VALUES ({flag.Id.Value}, {flag.Owner.Value}, 'Raised', {flag.RaisedBy}, {flag.RaisedAt.UtcTicks},
                    {CatalogSeed.Repository.ToString("D")}, {flag.DraftContentRevisionId.RevisionId.Value});
            INSERT INTO FlagDisplayNumbers (FlagId) VALUES ({flag.Id.Value});
            """, cancellationToken);
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task DirectEfMigration_StopsBeforeChangingLegacyData()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "direct.db");
        await CreateLegacyReviewsAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        IMigrator migrator = db.GetService<IMigrator>();

        NotSupportedException generatorError = Assert.Throws<NotSupportedException>(() =>
            migrator.GenerateScript(db.Database.GetMigrations().First(), db.Database.GetMigrations().Last()));
        Assert.Contains("epic database prepare", generatorError.Message, StringComparison.Ordinal);

        NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() => migrator.MigrateAsync());
        Assert.Contains("epic database prepare", error.Message, StringComparison.Ordinal);
        Assert.Equal(db.Database.GetMigrations().First(), Assert.Single(await db.Database.GetAppliedMigrationsAsync()));
        Assert.Equal("2026-11-01 01:00:00.1234567-04:00", await db.Database.SqlQueryRaw<string>("SELECT ObservedAtUtc AS Value FROM PullRequests").SingleAsync());
        await AssertNoTemporaryTablesOrBrokenReferencesAsync(db);
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task ApplyAsync_BrokenLegacyForeignKey_RejectsAndRollsBackTheUpgrade()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "orphan.db");
        await CreateLegacyReviewsAsync(path);
        await using (EpicDbContext broken = EpicDbContextFactory.Create(path))
        {
            await broken.Database.OpenConnectionAsync();
            await broken.Database.ExecuteSqlRawAsync("""
                PRAGMA foreign_keys = 0;
                UPDATE FindingNotes SET FindingId = 'missing';
                """);
        }

        SqliteSchemaException error = await Assert.ThrowsAsync<SqliteSchemaException>(() => EpicDatabaseMigrator.ApplyAsync(path).AsTask());
        Assert.Contains("invalid foreign keys", error.Message, StringComparison.Ordinal);

        await using EpicDbContext reopened = EpicDbContextFactory.Create(path);
        Assert.Equal(reopened.Database.GetMigrations().First(), Assert.Single(await reopened.Database.GetAppliedMigrationsAsync()));
        Assert.Equal("2026-11-01 01:00:00.1234567-04:00", await reopened.Database.SqlQueryRaw<string>("SELECT ObservedAtUtc AS Value FROM PullRequests").SingleAsync());
        Assert.Equal("missing", await reopened.Database.SqlQueryRaw<string>("SELECT FindingId AS Value FROM FindingNotes").SingleAsync());
        Assert.Empty(await reopened.Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_schema WHERE name GLOB 'ef_temp_*'").ToListAsync());
    }

    private static async Task CreateLegacyReviewsAsync(string path)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await MigrateToBaselineAsync(db);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO PullRequests (PullRequestId, Number, ProviderPrKey, RepositoryId, NativeRepositoryId, ProviderOrganization,
                Provider, ObservedAtUtc, CreatedAtUtc) VALUES ('pr',1,'number:1','repo','native','org','github',
                '2026-11-01 01:00:00.1234567-04:00','1965-01-01 00:00:00+02:00');
            INSERT INTO ContentRevisions (RepositoryId,RevisionId,ReferenceJson,EvidenceSchemaVersion,ContentJson,DigestSha256,
                RepositoryKey,Severity,ShortDescription,Title,ReportBytes)
                VALUES ('repo','r','null',1,'null',lower(hex(zeroblob(32))),'repo','High','text','title',X'');
            INSERT INTO Findings (FindingId,OwnerReference,SourceFlagId,InitialRevisionId,RepositoryId,CurrentRevisionId,PullRequestId,
                CreatedUtcTicks,UpdatedUtcTicks,CreatedOffsetMinutes,UpdatedOffsetMinutes,Version)
                VALUES ('finding','owner','','r','repo','r','pr',638000000000000001,638000000000000009,120,-240,0);
            INSERT INTO FindingNotes (FindingId, NoteId, Ordinal, Body, CreatedAt, UpdatedAt, PlacementJson)
                VALUES ('finding','note',0,'Retained note','2026-11-01 01:00:00.1234567-04:00','2026-11-01 05:00:00.9876543+00:00','null');
            """);
    }

    private static async Task AssertCurrentReviewsAsync(EpicDbContext db, bool issueApplied = true)
    {
        Assert.Equal(issueApplied ? db.Database.GetMigrations() : db.Database.GetMigrations().Take(2), await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(issueApplied ? 1 : 0, await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS Value FROM sqlite_schema WHERE name = 'FindingIssuePublications'
            """).SingleAsync());
        Assert.Equal(issueApplied ? 2 : 0, await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS Value FROM pragma_table_info('Flags') WHERE name IN ('SourceBranch', 'SourceCommit')
            """).SingleAsync());
        Assert.Equal(638000000000000001L, await db.Database.SqlQueryRaw<long>("SELECT CreatedUtc AS Value FROM Findings").SingleAsync());
        Assert.Equal(638000000000000009L, await db.Database.SqlQueryRaw<long>("SELECT UpdatedUtc AS Value FROM Findings").SingleAsync());
        Assert.Equal(new DateTime(2026, 11, 1, 5, 0, 0, DateTimeKind.Utc).AddTicks(1234567).Ticks,
            await db.Database.SqlQueryRaw<long>("SELECT ObservedAtUtc AS Value FROM PullRequests").SingleAsync());
        Assert.Equal(new DateTime(1964, 12, 31, 22, 0, 0, DateTimeKind.Utc).Ticks,
            await db.Database.SqlQueryRaw<long>("SELECT CreatedAtUtc AS Value FROM PullRequests").SingleAsync());
        Assert.Equal("pr", await db.Database.SqlQueryRaw<string>("SELECT PullRequestId AS Value FROM Findings").SingleAsync());
        Assert.Equal("Retained note", await db.Database.SqlQueryRaw<string>("SELECT Body AS Value FROM FindingNotes").SingleAsync());
        Assert.Equal(new DateTime(2026, 11, 1, 5, 0, 0, DateTimeKind.Utc).AddTicks(9876543).Ticks,
            await db.Database.SqlQueryRaw<long>("SELECT UpdatedAt AS Value FROM FindingNotes").SingleAsync());
        Assert.Equal(3, await db.Database.SqlQueryRaw<int>("""
            SELECT count(*) AS Value FROM sqlite_schema WHERE type = 'index' AND name IN
                ('IX_Flags_RaisedUtc_FlagId', 'IX_Findings_CreatedUtc_FindingId', 'IX_Findings_UpdatedUtc_FindingId')
            """).SingleAsync());
        await AssertNoTemporaryTablesOrBrokenReferencesAsync(db);
    }

    private static async Task AssertNoTemporaryTablesOrBrokenReferencesAsync(EpicDbContext db)
    {
        Assert.Empty(await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_schema WHERE name GLOB 'ef_temp_*'").ToListAsync());
        Assert.Empty(await db.Database.SqlQueryRaw<int>("SELECT 1 AS Value FROM pragma_foreign_key_check").ToListAsync());
    }

    private sealed class PrepareBeforeFirstWrite(string path) : DbTransactionInterceptor
    {
        public bool Completed { get; private set; }

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            if (!Completed)
            {
                // The first preparer read its original history, but has not yet taken the writer lock.
                await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);
                Completed = true;
            }

            return result;
        }
    }

    private sealed class InterruptedUpgradeException : Exception;

    private sealed class InterruptFirstUtcCommit(bool afterCommit) : DbTransactionInterceptor
    {
        private bool _armed;

        internal void Arm() => _armed = true;

        private void Interrupt(bool committed)
        {
            if (_armed && committed == afterCommit)
            {
                _armed = false;
                throw new InterruptedUpgradeException();
            }
        }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Interrupt(committed: false);
            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Interrupt(committed: true);
            return Task.CompletedTask;
        }
    }

    private sealed class ArmUtcInterruption(InterruptFirstUtcCommit interruption) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("UPDATE \"PullRequests\" SET \"ObservedAtUtc\"", StringComparison.Ordinal))
            {
                interruption.Arm();
            }

            return ValueTask.FromResult(result);
        }
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task ApplyAsync_DatabaseFromTheUtcSqlBase_AdmitsTheIssueTable()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "sql-base.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        string[] migrations = [.. db.Database.GetMigrations()];
        await MigrateToBaselineAsync(db);
        await db.Database.OpenConnectionAsync();
        await EpicDatabaseMigrator.ApplyReviewsUtcUpgradeAsync(db, migrations, 1, CancellationToken.None);
        Assert.Equal(migrations[..2], await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS Value FROM sqlite_schema WHERE name = 'FindingIssuePublications'
            """).SingleAsync());

        await EpicDatabaseMigrator.ApplyAsync(path);
        await EpicDatabaseMigrator.ApplyAsync(path);

        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM FindingIssuePublications").SingleAsync());
    }

    private static async Task RecordAsync(EpicDbContext db, string[] history)
    {
        await db.Database.ExecuteSqlRawAsync("DELETE FROM __EFMigrationsHistory;");
        foreach (string id in history)
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ({id}, {"11.0.0"})");
        }
    }
}
