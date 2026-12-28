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
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.ContractTests;

/// <summary>
/// Verifies how a database prepared before the migrations were consolidated joins the current baseline.
/// </summary>
[Property("Requirement", "database-schema-lineage")]
public sealed class SupersededHistoryTests
{
    private static Func<string, CancellationToken, ValueTask> Sut => EpicDatabaseMigrator.ApplyAsync;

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
    [Test]
    public async Task Prepare_DatabaseAtTheEndOfTheSupersededHistory_AdoptsTheBaselineAndKeepsData(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await MigrateToBaselineAsync(db);
        string workspace = Guid.NewGuid().ToString("D");
        db.InsertWorkspace(workspace, WorkspaceCatalogScope.OrganizationId.ToString("D"), "retained", "Retained workspace");
        await RecordAsync(db, s_superseded);

        // Act
        Func<Task> act = async () =>
            await WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<SqliteSchemaException>();

        await Sut(path, cancellationToken);
        await Sut(path, cancellationToken);

        await Assert.That(await db.Database.GetAppliedMigrationsAsync()).IsEquivalentTo(db.Database.GetMigrations(), CollectionOrdering.Matching);
        await WorkspacePersistence.VerifySchemaAsync(path, CancellationToken.None);
        await Assert.That(await db.Database.SqlQuery<string>(
            $"SELECT Name AS Value FROM Workspaces WHERE WorkspaceId = {workspace}").SingleAsync()).IsEqualTo("Retained workspace");
    }

    /// <summary>
    /// Keeps a database that never received the later superseded migrations from being treated as current.
    /// </summary>
    [Test]
    public async Task Prepare_DatabaseBehindTheEndOfTheSupersededHistory_FailsAndLeavesItsHistoryIntact(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await MigrateToBaselineAsync(db);
        await RecordAsync(db, s_superseded[..^1]);

        // Act
        Func<Task> act = () =>
            Sut(path, cancellationToken).AsTask();

        // Assert
        SqliteSchemaException error = (await Assert.That(act).ThrowsExactly<SqliteSchemaException>())!;

        await Assert.That(error.Message).Contains("Unsupported Epic database schema");
        await Assert.That(await db.Database.GetAppliedMigrationsAsync()).IsEquivalentTo(s_superseded[..^1], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses to relabel a file whose tables do not match the schema the superseded history ended at.
    /// </summary>
    [Test]
    public async Task Prepare_SupersededHistoryWithoutItsSchema_FailsBeforeChangingTheHistory(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE __EFMigrationsHistory (MigrationId TEXT PRIMARY KEY, ProductVersion TEXT NOT NULL);");
        await RecordAsync(db, s_superseded);

        // Act
        Func<Task> act = () => Sut(path, cancellationToken).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<SqliteSchemaException>();

        await Assert.That(await db.Database.GetAppliedMigrationsAsync()).IsEquivalentTo(s_superseded, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Adopts an equivalent checkout uniqueness key under a different index name and retains its checkout.
    /// </summary>
    [Test]
    public async Task Prepare_SupersededHistoryWithRenamedUniqueIndex_AdoptsTheBaselineAndKeepsCheckout(CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await MigrateToBaselineAsync(db);
        await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: cancellationToken, hasOwnership: false);
        await RecordAsync(db, s_superseded);
        await db.Database.ExecuteSqlRawAsync("""
            DROP INDEX IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey;
            CREATE UNIQUE INDEX LegacyCheckoutNames ON WorkspaceRepositories (WorkspaceId, CheckoutNameKey);
            """, cancellationToken);

        IQueryable<string> checkoutNameQuery = db.Database.SqlQuery<string>(
            $"SELECT CheckoutName AS Value FROM WorkspaceRepositories WHERE RepositoryId = {CatalogSeed.Repository}");
        string originalCheckoutName = await checkoutNameQuery.SingleAsync(cancellationToken);

        await Sut(path, cancellationToken);

        await Assert.That(await db.Database.GetAppliedMigrationsAsync(cancellationToken))
            .IsEquivalentTo(db.Database.GetMigrations(), CollectionOrdering.Matching);
        await Assert.That(await checkoutNameQuery.SingleAsync(cancellationToken)).IsEqualTo(originalCheckoutName);

        // The ownership rebuild recreates the index. The checkout name and its uniqueness rule survive.
        string[] columns = await db.Database.SqlQueryRaw<string>("""
            SELECT detail.name AS Value
            FROM pragma_index_list('WorkspaceRepositories') AS indexes
            JOIN pragma_index_info(indexes.name) AS detail
            WHERE indexes.name = 'IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey' AND indexes."unique" = 1
            ORDER BY detail.seqno
            """).ToArrayAsync(cancellationToken);
        await Assert.That(columns).IsEquivalentTo(["WorkspaceId", "CheckoutNameKey"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Protects the baseline uniqueness guarantees before an old history is replaced.
    /// </summary>
    [Test]
    [Arguments("missing")]
    [Arguments("not-unique")]
    [Arguments("reversed-columns")]
    [Arguments("partial")]
    [Arguments("expression")]
    [Arguments("extra-expression")]
    [Arguments("wrong-collation")]
    public async Task Prepare_SupersededHistoryWithDamagedCheckoutNameIndex_KeepsTheOriginalHistory(string damage, CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "epic.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await MigrateToBaselineAsync(db);
        await RecordAsync(db, s_superseded);
        const string index = "IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey";
        await db.Database.ExecuteSqlRawAsync("DROP INDEX IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey", cancellationToken);
        string? replacement = damage switch
        {
            "missing" => null,
            "not-unique" => "CREATE INDEX IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey ON WorkspaceRepositories (WorkspaceId, CheckoutNameKey)",
            "reversed-columns" => "CREATE UNIQUE INDEX IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey ON WorkspaceRepositories (CheckoutNameKey, WorkspaceId)",
            "partial" => "CREATE UNIQUE INDEX IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey ON WorkspaceRepositories (WorkspaceId, CheckoutNameKey) WHERE CheckoutNameKey <> ''",
            "expression" => "CREATE UNIQUE INDEX IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey ON WorkspaceRepositories (WorkspaceId, upper(CheckoutNameKey))",
            "extra-expression" => "CREATE UNIQUE INDEX IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey ON WorkspaceRepositories (WorkspaceId, CheckoutNameKey, length(CheckoutNameKey))",
            "wrong-collation" => "CREATE UNIQUE INDEX IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey ON WorkspaceRepositories (WorkspaceId, CheckoutNameKey COLLATE NOCASE)",
            _ => throw new ArgumentOutOfRangeException(nameof(damage))
        };
        if (replacement is not null)
        {
            await db.Database.ExecuteSqlRawAsync(replacement, cancellationToken);
        }

        SqliteSchemaException error = (await Assert.That(() => Sut(path, cancellationToken).AsTask())
            .ThrowsExactly<SqliteSchemaException>())!;
        await Assert.That(error.Message).Contains(index, StringComparison.Ordinal);
        await Assert.That(await db.Database.GetAppliedMigrationsAsync(cancellationToken))
            .IsEquivalentTo(s_superseded, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Keeps the stale preparer moving forward after a competing preparer finishes the migration.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Prepare_AnotherPreparerWinsAfterHistoryRead_OnlyMovesForward(bool superseded, CancellationToken cancellationToken)
    {
        // Arrange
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
        // The interceptor completes a second migration before the first can write. This scenario checks ordering.
        using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        watchdog.CancelAfter(TimeSpan.FromMinutes(2));

        // Act
        await using (var stale = new EpicDbContext(options))
        {
            await EpicDatabaseMigrator.ApplyAsync(stale, watchdog.Token, preparationTimeout: CancellationToken.None);
        }

        // Assert
        await Assert.That(competing.Completed).IsTrue();
        await using EpicDbContext reopened = EpicDbContextFactory.Create(path);
        await Assert.That(await reopened.Database.GetAppliedMigrationsAsync(watchdog.Token)).IsEquivalentTo(reopened.Database.GetMigrations(), CollectionOrdering.Matching);
        await AssertNoTemporaryTablesOrBrokenReferencesAsync(reopened);
    }

    /// <summary>
    /// Gives the file the schema the superseded history ended at: the baseline, without any later migration.
    /// </summary>
    private static Task MigrateToBaselineAsync(EpicDbContext db) =>
        db.GetService<IMigrator>().MigrateAsync(db.Database.GetMigrations().First());

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task ApplyAsync_LegacyTimestamps_KeepTheInstantAndSevenFractionalDigits(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "utc.db");
        await CreateLegacyReviewsAsync(path);

        await Sut(path, cancellationToken);

        // Act
        await using EpicDbContext db = EpicDbContextFactory.Create(path);

        // Assert
        await AssertCurrentReviewsAsync(db);
    }

    [Test, Property("Requirement", "review-stored-formats")]
    [Arguments("2026-11-01T05:00:00.1234567Z", 1234567)]
    [Arguments("2026-11-01T05:00:00Z", 0)]
    public async Task ApplyAsync_LegacyZuluCreationTime_IsNotErased(string timestamp, int fractionalTicks, CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "zulu.db");
        await CreateLegacyReviewsAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlAsync($"UPDATE PullRequests SET CreatedAtUtc = {timestamp};");
        long expected = new DateTime(2026, 11, 1, 5, 0, 0, DateTimeKind.Utc).AddTicks(fractionalTicks).Ticks;

        await Sut(path, cancellationToken);

        // Act
        var actual = await db.Database.SqlQueryRaw<long?>("SELECT CreatedAtUtc AS Value FROM PullRequests").SingleAsync();

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
        await Assert.That(await db.Database.SqlQueryRaw<long?>("SELECT ClosedAtUtc AS Value FROM PullRequests").SingleAsync()).IsNull();
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task ApplyAsync_UnreadableOptionalTimestamp_RejectsInsteadOfClearingIt(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "bad-timestamp.db");
        await CreateLegacyReviewsAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlRawAsync("UPDATE PullRequests SET ClosedAtUtc = 'not-a-timestamp';");

        // Act
        Func<Task> act = () => Sut(path, cancellationToken).AsTask();

        // Assert
        SqliteException error = (await Assert.That(act).ThrowsExactly<SqliteException>())!;
        await Assert.That(error.Message).Contains("A legacy Reviews timestamp could not be read.", StringComparison.Ordinal);

        await Assert.That((await db.Database.GetAppliedMigrationsAsync()).Single()).IsEqualTo(db.Database.GetMigrations().First());
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT ClosedAtUtc AS Value FROM PullRequests").SingleAsync()).IsEqualTo("not-a-timestamp");
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT CreatedAtUtc AS Value FROM PullRequests").SingleAsync()).IsEqualTo("1965-01-01 00:00:00+02:00");
        await AssertNoTemporaryTablesOrBrokenReferencesAsync(db);
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task ApplyAsync_UnrelatedSchemaDrift_LeavesTimestampsAndHistoryUnchanged(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "schema-drift.db");
        await CreateLegacyReviewsAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE SettingsDocuments RENAME TO UnexpectedSettingsDocuments;");

        // Act
        Func<Task> act = () => Sut(path, cancellationToken).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<SqliteSchemaException>();

        await Assert.That((await db.Database.GetAppliedMigrationsAsync()).Single()).IsEqualTo(db.Database.GetMigrations().First());
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT CreatedAtUtc AS Value FROM PullRequests").SingleAsync()).IsEqualTo("1965-01-01 00:00:00+02:00");
        await Assert.That(await db.Database.SqlQueryRaw<long>("SELECT CreatedUtcTicks AS Value FROM Findings").SingleAsync()).IsEqualTo(638000000000000001L);
        await AssertNoTemporaryTablesOrBrokenReferencesAsync(db);
    }

    [Test, Property("Requirement", "review-stored-formats")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ApplyAsync_ExtraColumnOnRebuiltTable_PreservesColumnValueAndHistory(bool superseded, CancellationToken cancellationToken)
    {
        // Arrange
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

        // Act
        Func<Task> act = () =>
            Sut(path, cancellationToken).AsTask();

        // Assert
        SqliteSchemaException error = (await Assert.That(act).ThrowsExactly<SqliteSchemaException>())!;

        await Assert.That(error.Message).Contains("Unexpected database column PullRequests.ExtraValue.", StringComparison.Ordinal);
        await Assert.That(await db.Database.GetAppliedMigrationsAsync()).IsEquivalentTo(history, CollectionOrdering.Matching);
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT ExtraValue AS Value FROM PullRequests").SingleAsync()).IsEqualTo("keep me");
    }

    [Test, Property("Requirement", "review-stored-formats")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ApplyAsync_InterruptedAtFirstUtcCommit_ReopensAndConverges(bool afterCommit, CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "interrupted.db");
        await CreateLegacyReviewsAsync(path);
        var interruption = new InterruptFirstUtcCommit(afterCommit);

        // Act
        DbContextOptions<EpicDbContext> options = new DbContextOptionsBuilder<EpicDbContext>(EpicDbContextFactory.Options(path))
            .AddInterceptors(interruption, new ArmUtcInterruption(interruption)).Options;

        // Assert
        await using (var interrupted = new EpicDbContext(options))
        {
            await Assert.That(() => EpicDatabaseMigrator.ApplyAsync(interrupted, CancellationToken.None).AsTask()).ThrowsExactly<InterruptedUpgradeException>();
            await Assert.That(await interrupted.Database.SqlQueryRaw<int>("SELECT [foreign_keys] AS Value FROM pragma_foreign_keys").SingleAsync()).IsEqualTo(1);
        }

        await using (EpicDbContext reopened = EpicDbContextFactory.Create(path))
        {
            if (afterCommit)
            {
                await AssertCurrentReviewsAsync(reopened, issueApplied: false);
            }
            else
            {
                await Assert.That((await reopened.Database.GetAppliedMigrationsAsync()).Single()).IsEqualTo(reopened.Database.GetMigrations().First());
                await Assert.That(await reopened.Database.SqlQueryRaw<string>("SELECT ObservedAtUtc AS Value FROM PullRequests").SingleAsync()).IsEqualTo("2026-11-01 01:00:00.1234567-04:00");
                await Assert.That(await reopened.Database.SqlQueryRaw<long>("SELECT CreatedUtcTicks AS Value FROM Findings").SingleAsync()).IsEqualTo(638000000000000001L);
                await AssertNoTemporaryTablesOrBrokenReferencesAsync(reopened);
            }
        }

        await Sut(path, cancellationToken);
        await using EpicDbContext current = EpicDbContextFactory.Create(path);
        await AssertCurrentReviewsAsync(current);
    }

    /// <summary>
    /// Upgrading either legacy shape preserves its source and original raising time.
    /// </summary>
    [Test, Arguments(false), Arguments(true)]
    [Property("Requirement", "review-stored-formats"), Property("Requirement", "flag-decision-provenance")]
    public async Task ApplyAsync_FlagFromBeforeHostedSourceMigration_PreservesSourceAndTime(bool recordedCommit, CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "legacy-flag.db");
        string startingMigration = recordedCommit ? FlagSourceMigration : FlagSourcePredecessor;
        await StageHistoricalFlagAsync(path, startingMigration, recordedCommit, hosted: null, cancellationToken);

        await Sut(path, cancellationToken);

        var catalog = new SqliteWorkspaceCatalogQueryService(path);
        ReviewsUnitOfWork reviews = ReviewAdapters.UnitOfWork(path);
        var query = new SqliteReviewQueryService(reviews, new ReviewsWorkspaceAssignments(catalog), catalog);

        // Act
        System.Collections.Immutable.ImmutableArray<FlagSummary> actual = (await query.ReadAsync(new(CatalogSeed.Workspace), cancellationToken)).Flags.Items;

        // Assert
        FlagSummary summary = await Assert.That(actual).HasSingleItem();
        FlagReviewSource? expectedSource = recordedCommit ? new(s_legacyFlag.Branch, s_legacyFlag.Commit, CommitUrl: null) : null;
        await Assert.That(summary.Source).IsEqualTo(expectedSource);
        await Assert.That(summary.RaisedBy.RaisedAt).IsEqualTo(s_legacyRaisedAt);
        FlagDetail detail = (await Assert.That(await query.FindFlagAsync(CatalogSeed.Workspace, s_legacyFlag.FlagId, cancellationToken)).IsTypeOf<FlagDetail>())!;
        await Assert.That(detail.Summary).IsEqualTo(summary);
        await Assert.That(detail.Revision.Id).IsEqualTo("flag-legacy-flag");
        var flags = new SqliteFlagStorageService(reviews);
        RetainedFlag retained = (await Assert.That(await flags.FindAsync(new(s_legacyFlag.FlagId), cancellationToken)).IsTypeOf<RetainedFlag>())!;
        await Assert.That(retained.Flag.Source).IsEqualTo(recordedCommit ? new FlagSource(s_legacyFlag.Branch, s_legacyFlag.Commit) : null);
    }

    /// <summary>
    /// A valid replay of either migrated shape returns its original receipt and source.
    /// </summary>
    [Test, Arguments(false), Arguments(true)]
    [Property("Requirement", "flag-decision-provenance")]
    public async Task RegisterAsync_UpgradedFlagWithMatchingEvidence_ReplaysOriginalRegistration(bool recordedCommit, CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "replay.db");
        await PrepareUpgradedFlagAsync(path, recordedCommit, cancellationToken);
        var storage = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(path));
        var registrations = new FlagRegistrationService(storage, new ReviewsWorkspaceAssignments(new SqliteWorkspaceCatalogQueryService(path)), new FlagMigrationClock(),
            LocalOnlyHostedCommitVerifier.Instance);
        RegisterFlag retry = recordedCommit ? s_legacyFlag : s_legacyFlag with { Branch = null, Commit = new string('a', 40) };

        // Act
        RegisteredFlag replay = await registrations.RegisterAsync(retry, cancellationToken);

        // Assert
        await Assert.That(replay).IsEqualTo(new RegisteredFlag(s_legacyFlag.FlagId, "FLG-0001", "Raised", s_legacyFlag.Title, "Medium", "flag-legacy-flag"));
        RetainedFlag retained = (await Assert.That(await storage.FindAsync(new(s_legacyFlag.FlagId), cancellationToken)).IsTypeOf<RetainedFlag>())!;
        await Assert.That(retained.Flag.Source).IsEqualTo(recordedCommit ? new FlagSource(s_legacyFlag.Branch, s_legacyFlag.Commit) : null);
    }

    /// <summary>
    /// A legacy Flag without source still rejects a replay that changes its evidence.
    /// </summary>
    [Test, Property("Requirement", "flag-decision-provenance")]
    public async Task RegisterAsync_UpgradedFlagWithDifferentEvidence_ReportsConflict(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "conflict.db");
        await PrepareUpgradedFlagAsync(path, recordedCommit: false, cancellationToken);
        var storage = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(path));
        var registrations = new FlagRegistrationService(storage, new ReviewsWorkspaceAssignments(new SqliteWorkspaceCatalogQueryService(path)), new FlagMigrationClock(),
            LocalOnlyHostedCommitVerifier.Instance);
        RegisterFlag changed = s_legacyFlag with { ShortDescription = "A different consequence." };

        // Act
        Func<Task> act = () => registrations.RegisterAsync(changed, cancellationToken);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("different registration", StringComparison.Ordinal);
    }

    /// <summary>
    /// A verdict on either upgraded Flag shape retains its historical source.
    /// </summary>
    [Test, Arguments(false), Arguments(true)]
    [Property("Requirement", "flag-decision-provenance")]
    public async Task DecideAsync_UpgradedFlag_PreservesSourceOnDismissal(bool recordedCommit, CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "decision.db");
        await PrepareUpgradedFlagAsync(path, recordedCommit, cancellationToken);
        var catalog = new SqliteWorkspaceCatalogQueryService(path);
        var storage = new SqliteFlagDecisionStorageService(ReviewAdapters.UnitOfWork(path), new ReviewsWorkspaceAssignments(catalog));
        var decisions = new FlagDecisionService(storage, new FlagMigrationClock());

        // Act
        FlagDecisionReceipt receipt = await decisions.DecideAsync(
            new(CatalogSeed.Workspace, s_legacyFlag.FlagId, "flag-legacy-flag", FlagVerdict.Dismissed, "Reviewer"), cancellationToken);

        // Assert
        await Assert.That(receipt.Verdict).IsEqualTo(FlagVerdict.Dismissed);
        Flag retained = await ReviewTestData.LoadFlagAsync(storage, CatalogSeed.Workspace, new(s_legacyFlag.FlagId), cancellationToken);
        await Assert.That(retained.State).IsEqualTo(FlagState.Dismissed);
        await Assert.That(retained.Source).IsEqualTo(recordedCommit ? new FlagSource(s_legacyFlag.Branch, s_legacyFlag.Commit) : null);
        await Assert.That(retained.RaisedAt).IsEqualTo(s_legacyRaisedAt);
    }

    /// <summary>
    /// Each partial source write is rejected by its SQLite constraint.
    /// </summary>
    [Test, Property("Requirement", "review-stored-formats")]
    [Arguments("UPDATE Flags SET SourceBranch = {0}", "topic", "CK_Flags_SourcePair")]
    [Arguments("UPDATE Flags SET SourceCommit = {0}", "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207", "CK_Flags_SourcePair")]
    [Arguments("UPDATE Flags SET SourceHostedRepositoryJson = {0}", "{}", "CK_Flags_HostedSourceCommit")]
    public async Task FlagSourceConstraints_PartialSourceUpdate_RejectsTheWrite(string statement, string value, string constraint, CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "constraint.db");
        await PrepareUpgradedFlagAsync(path, recordedCommit: false, cancellationToken);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);

        // Act
        Func<Task<int>> act = () => db.Database.ExecuteSqlRawAsync(statement, [value], cancellationToken);

        // Assert
        SqliteException error = (await Assert.That(act).ThrowsExactly<SqliteException>())!;

        await Assert.That(error.SqliteExtendedErrorCode).IsEqualTo(275);
        await Assert.That(error.Message).Contains(constraint, StringComparison.Ordinal);
    }

    /// <summary>
    /// Refusing the commit-source downgrade preserves the branch, SHA and full migration history.
    /// </summary>
    [Test, Property("Requirement", "review-stored-formats")]
    public async Task FlagSourceMigration_RefusedDowngrade_PreservesSourceAndHistory(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "flag-source.db");

        // Act
        await StageHistoricalFlagAsync(path, FlagSourceMigration, recordedCommit: true, hosted: null, cancellationToken);

        // Assert
        await AssertDowngradePreservesSourceAsync(path, FlagSourceMigration, FlagSourcePredecessor,
            "The Flag source migration cannot be downgraded.", cancellationToken);
    }

    /// <summary>
    /// Refusing the hosted-source downgrade also preserves the exact stored provider observation.
    /// </summary>
    [Test, Property("Requirement", "review-stored-formats")]
    public async Task FlagHostedSourceMigration_RefusedDowngrade_PreservesHostedSnapshotAndHistory(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "flag-hosted-source.db");
        const string hosted = """{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/"}""";
        await StageHistoricalFlagAsync(path, FlagHostedSourceMigration, recordedCommit: true, hosted, cancellationToken);

        await AssertDowngradePreservesSourceAsync(path, FlagHostedSourceMigration, FlagSourceMigration,
            "The hosted Flag source migration cannot be downgraded.", cancellationToken);

        await using EpicDbContext reopened = EpicDbContextFactory.Create(path);

        // Act
        var actual = await reopened.Database.SqlQueryRaw<string>("SELECT SourceHostedRepositoryJson AS Value FROM Flags").SingleAsync(cancellationToken);

        // Assert
        await Assert.That(actual).IsEqualTo(hosted);
    }

    private static async Task AssertDowngradePreservesSourceAsync(string path, string migration, string predecessor, string message,
        CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        string[] history = [.. await db.Database.GetAppliedMigrationsAsync(cancellationToken)];
        await Assert.That(history[^1]).IsEqualTo(migration);

        NotSupportedException error = (await Assert.That(() =>
            db.GetService<IMigrator>().MigrateAsync(predecessor, cancellationToken)).ThrowsExactly<NotSupportedException>())!;

        await Assert.That(error.Message).Contains(message, StringComparison.Ordinal);
        await using EpicDbContext reopened = EpicDbContextFactory.Create(path);
        await Assert.That(await reopened.Database.GetAppliedMigrationsAsync(cancellationToken)).IsEquivalentTo(history, CollectionOrdering.Matching);
        await Assert.That(await reopened.Database.SqlQueryRaw<string>("SELECT SourceBranch AS Value FROM Flags").SingleAsync(cancellationToken)).IsEqualTo(s_legacyFlag.Branch);
        await Assert.That(await reopened.Database.SqlQueryRaw<string>("SELECT SourceCommit AS Value FROM Flags").SingleAsync(cancellationToken)).IsEqualTo(s_legacyFlag.Commit);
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
        await Assert.That((await db.Database.GetAppliedMigrationsAsync(cancellationToken)).Last()).IsEqualTo(migration);
        await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: cancellationToken, hasOwnership: false);
        // The database stops at a historical migration, which the Workspace adapter cannot read.
        var catalog = new PreUpgradeWorkspaceCatalog(path);
        RepositoryCheckout checkout = await Assert.That(catalog.ListRepositories(CatalogSeed.Workspace, cancellationToken: cancellationToken)).HasSingleItem();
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

    private static async Task SeedFlagRowAsync(EpicDbContext db, ReviewsUnitOfWork reviews, IWorkspaceCatalogQueryService catalog,
        Flag flag, CancellationToken cancellationToken)
    {
        // Use the stable revision writer, then insert the Flag with columns shared by the historical schemas.
        await ReviewTestData.RetainFindingAsync(new SqliteFindingStorageService(reviews, catalog, new ReviewsWorkspaceAssignments(catalog)),
            DomainFinding.CreateDirect(new("seed"), flag.Owner, flag.DraftContentRevision, flag.RaisedAt),
            CatalogSeed.Repository, "legacy-evidence", cancellationToken);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO Flags (FlagId, OwnerReference, State, RaisedBy, RaisedUtc, RepositoryId, RevisionId)
                VALUES ({flag.Id.Value}, {flag.Owner.Value}, 'Raised', {flag.RaisedBy}, {flag.RaisedAt.UtcTicks},
                    {CatalogSeed.Repository.ToString("D")}, {flag.DraftContentRevisionId.RevisionId.Value});
            INSERT INTO FlagDisplayNumbers (FlagId) VALUES ({flag.Id.Value});
            """, cancellationToken);
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task DirectEfMigration_StopsBeforeChangingLegacyData()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "direct.db");
        await CreateLegacyReviewsAsync(path);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        IMigrator migrator = db.GetService<IMigrator>();

        // Act
        Func<string> act = () =>
            migrator.GenerateScript(db.Database.GetMigrations().First(), db.Database.GetMigrations().Last());

        // Assert
        NotSupportedException generatorError = (await Assert.That(act).ThrowsExactly<NotSupportedException>())!;
        await Assert.That(generatorError.Message).Contains("epic database prepare", StringComparison.Ordinal);

        NotSupportedException error = (await Assert.That(() => migrator.MigrateAsync()).ThrowsExactly<NotSupportedException>())!;
        await Assert.That(error.Message).Contains("epic database prepare", StringComparison.Ordinal);
        await Assert.That((await db.Database.GetAppliedMigrationsAsync()).Single()).IsEqualTo(db.Database.GetMigrations().First());
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT ObservedAtUtc AS Value FROM PullRequests").SingleAsync()).IsEqualTo("2026-11-01 01:00:00.1234567-04:00");
        await AssertNoTemporaryTablesOrBrokenReferencesAsync(db);
    }

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task ApplyAsync_BrokenLegacyForeignKey_RejectsAndRollsBackTheUpgrade(CancellationToken cancellationToken)
    {
        // Arrange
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

        // Act
        Func<Task> act = () => Sut(path, cancellationToken).AsTask();

        // Assert
        SqliteSchemaException error = (await Assert.That(act).ThrowsExactly<SqliteSchemaException>())!;
        await Assert.That(error.Message).Contains("invalid foreign keys", StringComparison.Ordinal);

        await using EpicDbContext reopened = EpicDbContextFactory.Create(path);
        await Assert.That((await reopened.Database.GetAppliedMigrationsAsync()).Single()).IsEqualTo(reopened.Database.GetMigrations().First());
        await Assert.That(await reopened.Database.SqlQueryRaw<string>("SELECT ObservedAtUtc AS Value FROM PullRequests").SingleAsync()).IsEqualTo("2026-11-01 01:00:00.1234567-04:00");
        await Assert.That(await reopened.Database.SqlQueryRaw<string>("SELECT FindingId AS Value FROM FindingNotes").SingleAsync()).IsEqualTo("missing");
        await Assert.That(await reopened.Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_schema WHERE name GLOB 'ef_temp_*'").ToListAsync()).IsEmpty();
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
        await Assert.That(await db.Database.GetAppliedMigrationsAsync()).IsEquivalentTo(issueApplied ? db.Database.GetMigrations() : db.Database.GetMigrations().Take(2), CollectionOrdering.Matching);
        await Assert.That(await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS Value FROM sqlite_schema WHERE name = 'FindingIssuePublications'
            """).SingleAsync()).IsEqualTo(issueApplied ? 1 : 0);
        await Assert.That(await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS Value FROM pragma_table_info('Flags') WHERE name IN ('SourceBranch', 'SourceCommit')
            """).SingleAsync()).IsEqualTo(issueApplied ? 2 : 0);
        await Assert.That(await db.Database.SqlQueryRaw<long>("SELECT CreatedUtc AS Value FROM Findings").SingleAsync()).IsEqualTo(638000000000000001L);
        await Assert.That(await db.Database.SqlQueryRaw<long>("SELECT UpdatedUtc AS Value FROM Findings").SingleAsync()).IsEqualTo(638000000000000009L);
        await Assert.That(await db.Database.SqlQueryRaw<long>("SELECT ObservedAtUtc AS Value FROM PullRequests").SingleAsync()).IsEqualTo(new DateTime(2026, 11, 1, 5, 0, 0, DateTimeKind.Utc).AddTicks(1234567).Ticks);
        await Assert.That(await db.Database.SqlQueryRaw<long>("SELECT CreatedAtUtc AS Value FROM PullRequests").SingleAsync()).IsEqualTo(new DateTime(1964, 12, 31, 22, 0, 0, DateTimeKind.Utc).Ticks);
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT PullRequestId AS Value FROM Findings").SingleAsync()).IsEqualTo("pr");
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT Body AS Value FROM FindingNotes").SingleAsync()).IsEqualTo("Retained note");
        await Assert.That(await db.Database.SqlQueryRaw<long>("SELECT UpdatedAt AS Value FROM FindingNotes").SingleAsync()).IsEqualTo(new DateTime(2026, 11, 1, 5, 0, 0, DateTimeKind.Utc).AddTicks(9876543).Ticks);
        await Assert.That(await db.Database.SqlQueryRaw<int>("""
            SELECT count(*) AS Value FROM sqlite_schema WHERE type = 'index' AND name IN
                ('IX_Flags_RaisedUtc_FlagId', 'IX_Findings_CreatedUtc_FindingId', 'IX_Findings_UpdatedUtc_FindingId')
            """).SingleAsync()).IsEqualTo(3);
        await AssertNoTemporaryTablesOrBrokenReferencesAsync(db);
    }

    private static async Task AssertNoTemporaryTablesOrBrokenReferencesAsync(EpicDbContext db)
    {
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_schema WHERE name GLOB 'ef_temp_*'").ToListAsync()).IsEmpty();
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT 1 AS Value FROM pragma_foreign_key_check").ToListAsync()).IsEmpty();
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
                await using EpicDbContext other = EpicDbContextFactory.Create(path);
                await EpicDatabaseMigrator.ApplyAsync(other, cancellationToken, preparationTimeout: CancellationToken.None);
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

    [Test, Property("Requirement", "review-stored-formats")]
    public async Task ApplyAsync_DatabaseFromTheUtcSqlBase_AdmitsTheIssueTable(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "sql-base.db");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        string[] migrations = [.. db.Database.GetMigrations()];
        await MigrateToBaselineAsync(db);
        await db.Database.OpenConnectionAsync();
        await EpicDatabaseMigrator.ApplyReviewsUtcUpgradeAsync(db, migrations, 1, CancellationToken.None);

        // Act
        IEnumerable<string> actual = await db.Database.GetAppliedMigrationsAsync();

        // Assert
        await Assert.That(actual).IsEquivalentTo(migrations[..2], CollectionOrdering.Matching);
        await Assert.That(await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS Value FROM sqlite_schema WHERE name = 'FindingIssuePublications'
            """).SingleAsync()).IsEqualTo(0);

        await Sut(path, cancellationToken);
        await Sut(path, cancellationToken);

        await Assert.That(await db.Database.GetAppliedMigrationsAsync()).IsEquivalentTo(db.Database.GetMigrations(), CollectionOrdering.Matching);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM FindingIssuePublications").SingleAsync()).IsEqualTo(0);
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
