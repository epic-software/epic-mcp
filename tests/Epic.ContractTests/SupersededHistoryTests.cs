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
/// Verifies how a database prepared before the migrations were consolidated joins the current baseline.
/// </summary>
[Trait("Requirement", "database-schema-lineage")]
public sealed class SupersededHistoryTests
{
    private const string FlagSourcePredecessor = "20261129154506_AddScenarioPlacementAndRelationshipVersion";
    private const string FlagSourceMigration = "20261201192801_AddFlagSource";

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

    [Fact, Trait("Requirement", "review-stored-formats"), Trait("Requirement", "flag-decision-provenance")]
    public async Task ApplyAsync_FlagAtSourceMigrationPredecessor_KeepsItsTimeAndAllowsReplayAndDecision()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "legacy-flag.db");
        CancellationToken token = TestContext.Current.CancellationToken;
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        string[] migrations = [.. db.Database.GetMigrations()];
        await MigrateToBaselineAsync(db);
        await db.Database.OpenConnectionAsync(token);
        await EpicDatabaseMigrator.ApplyReviewsUtcUpgradeAsync(db, migrations, 1, token);
        await db.GetService<IMigrator>().MigrateAsync(FlagSourcePredecessor, token);
        Assert.Equal(FlagSourcePredecessor, (await db.Database.GetAppliedMigrationsAsync(token)).Last());
        await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: token);

        DateTimeOffset raisedAt = new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero).AddTicks(1234567);
        var request = new RegisterFlag("legacy-flag", CatalogSeed.Workspace, CatalogSeed.Repository, "Concern",
            "A retained consequence.", "Raiser", ReviewTestData.Source.Commit, new EvidencePayload(), Branch: "topic");
        var catalog = new SqliteWorkspaceCatalogQueryService(path);
        RepositoryCheckout checkout = Assert.Single(catalog.ListRepositories(CatalogSeed.Workspace, cancellationToken: token));
        Flag flag = request.Raise(checkout.ShortName ?? checkout.RepositoryName, raisedAt);
        ReviewsUnitOfWork reviews = ReviewAdapters.UnitOfWork(path);
        string revisionId = flag.DraftContentRevisionId.RevisionId.Value;
        string repository = CatalogSeed.Repository.ToString("D");

        // Stage a valid artifact through a writer whose schema is unchanged, then seed the Flag in its previous shape.
        await ReviewTestData.RetainFindingAsync(new SqliteFindingStorageService(reviews, catalog),
            DomainFinding.CreateDirect(new("seed"), flag.Owner, flag.DraftContentRevision, raisedAt),
            CatalogSeed.Repository, "legacy-evidence", token);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO Flags (FlagId, OwnerReference, State, RaisedBy, RaisedUtc, RepositoryId, RevisionId)
                VALUES ({request.FlagId}, {flag.Owner.Value}, 'Raised', {flag.RaisedBy}, {raisedAt.UtcTicks}, {repository}, {revisionId});
            INSERT INTO FlagDisplayNumbers (FlagId) VALUES ({request.FlagId});
            """, token);

        await EpicDatabaseMigrator.ApplyAsync(path, token);

        var query = new SqliteReviewQueryService(reviews, catalog);
        FlagSummary summary = Assert.Single((await query.ReadAsync(new(CatalogSeed.Workspace), token)).Flags.Items);
        Assert.Null(summary.Source);
        Assert.Equal(raisedAt, summary.RaisedBy.RaisedAt);
        FlagDetail detail = Assert.IsType<FlagDetail>(await query.FindFlagAsync(CatalogSeed.Workspace, request.FlagId, token));
        Assert.Equal(summary, detail.Summary);
        Assert.Equal(revisionId, detail.Revision.Id);

        SqliteException branchOnly = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE Flags SET SourceBranch = 'topic' WHERE FlagId = {request.FlagId}", token));
        SqliteException commitOnly = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE Flags SET SourceCommit = {ReviewTestData.Source.Commit} WHERE FlagId = {request.FlagId}", token));
        Assert.Equal(275, branchOnly.SqliteExtendedErrorCode);
        Assert.Equal(275, commitOnly.SqliteExtendedErrorCode);

        var registration = new FlagRegistrationService(new SqliteFlagStorageService(reviews), catalog, TimeProvider.System);
        RegisterFlag retry = request with { Branch = null, Commit = new string('a', 40) };
        RegisteredFlag replay = await registration.RegisterAsync(retry, token);
        Assert.Equal(new RegisteredFlag(summary.Id, summary.DisplayId, "Raised", request.Title, "Medium", revisionId), replay);
        await Assert.ThrowsAsync<ReviewConflictException>(() =>
            registration.RegisterAsync(retry with { ShortDescription = "A different consequence." }, token));

        var decisions = new FlagDecisionService(new SqliteFlagDecisionStorageService(reviews, catalog), TimeProvider.System);
        FlagDecisionReceipt receipt = await decisions.DecideAsync(
            new(CatalogSeed.Workspace, request.FlagId, revisionId, FlagVerdict.Dismissed, "Reviewer"), token);
        Assert.Equal(FlagVerdict.Dismissed, receipt.Verdict);
        FlagSummary dismissed = Assert.Single((await query.ReadAsync(new(CatalogSeed.Workspace), token)).Flags.Items);
        Assert.Null(dismissed.Source);
        Assert.Equal(raisedAt, dismissed.RaisedBy.RaisedAt);
    }

    [Fact, Trait("Requirement", "review-stored-formats")]
    public async Task FlagSourceMigration_RefusesDowngradeToItsImmediatePredecessor()
    {
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "flag-migration.db");
        CancellationToken token = TestContext.Current.CancellationToken;
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        string[] migrations = [.. db.Database.GetMigrations()];
        await MigrateToBaselineAsync(db);
        await db.Database.OpenConnectionAsync(token);
        await EpicDatabaseMigrator.ApplyReviewsUtcUpgradeAsync(db, migrations, 1, token);

        IMigrator migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(FlagSourceMigration, token);
        NotSupportedException downgradeError = await Assert.ThrowsAsync<NotSupportedException>(() =>
            migrator.MigrateAsync(FlagSourcePredecessor, token));
        Assert.Contains("The Flag source migration cannot be downgraded.", downgradeError.Message, StringComparison.Ordinal);
        Assert.Equal(FlagSourceMigration, (await db.Database.GetAppliedMigrationsAsync(token)).Last());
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
