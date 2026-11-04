using Epic.Domain.Reviews;
using Epic.Domain.Reviews.Flag;
using Epic.Labs.Findings;
using Epic.Labs.Findings.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using Xunit;

namespace Epic.ContractTests;

[Trait("Boundary", "Contract")]
public sealed class FindingsPersistenceTests
{
    private static readonly CancellationToken Token = CancellationToken.None;
    private static readonly RegisterFinding Request = new(" exact ", "First", "Description", "owner",
        "repo", "r1", 1, "major", "YQ0K");
    private static readonly DateTimeOffset Later = new(2099, 1, 1, 9, 30, 0, TimeSpan.FromHours(5.5));

    [Fact, Trait("Requirement", "finding-generated-schema")]
    public async Task GenerateDatabase_MatchesTheFindingModelAndLeavesTheTablesEmpty()
    {
        using var directory = new TemporaryDirectory();
        await using var db = Context(directory);
        Assert.False(db.Database.HasPendingModelChanges());

        await FindingsDatabaseMigrator.ApplyAsync(db.Database.GetDbConnection().DataSource, Token);

        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        Assert.Empty(await db.Set<FindingRow>().ToListAsync(Token));
        Assert.Empty(await db.Set<NoteRow>().ToListAsync(Token));
        Assert.Empty(await db.Set<RevisionRow>().ToListAsync(Token));
        Assert.Empty(await db.Set<RegistrationReceiptRow>().ToListAsync(Token));
    }


    [Fact, Trait("Requirement", "finding-pull-request-link")]
    public async Task RegisterAsync_PersistsAnExternalPullRequestAndKeepsItsForkAndDraftState()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var service = new FindingService(repository);
        var target = new Epic.Domain.Reviews.PullRequest.RepositoryIdentity("github", "organization", "native-target");
        var source = new Epic.Domain.Reviews.PullRequest.RepositoryIdentity("github", "fork-owner", "native-source");
        var observation = new Epic.Domain.Reviews.PullRequest.PullRequest(target, null, "change/A-21", source,
            "refs/heads/topic", "refs/heads/main", "Changes", "open", true, null, null, null,
            new Uri("https://example.test/review/change-A-21"), Later);
        var registered = await service.RegisterAsync(Request with { PullRequest = observation }, Token);

        var loaded = (await service.GetAsync(registered.Id, Token))!.Detail!.PullRequest!;
        Assert.Equal("external:change/A-21", loaded.Reference);
        Assert.Equal(target, loaded.TargetRepository);
        Assert.Equal(source, loaded.SourceRepository);
        Assert.Equal("refs/heads/main", loaded.TargetRefName);
        Assert.Equal("open", loaded.Status);
        Assert.True(loaded.IsDraft);
        Assert.Null(loaded.CreatedBy);
        Assert.Equal(Later.ToUniversalTime(), loaded.ObservedAtUtc);
        Assert.Equal(registered.Id, (await service.RegisterAsync(Request with { PullRequest = observation }, Token)).Id);
        await Assert.ThrowsAsync<ArgumentException>(() => service.RegisterAsync(Request, Token).AsTask());
    }

    [Fact, Trait("Requirement", "finding-display-identity")]
    public async Task DisplayNumbers_AreUniqueAndReplayKeepsTheSameNumber()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var service = new FindingService(repository);
        var first = await service.RegisterAsync(Request, Token);
        var second = await service.RegisterAsync(Request with { OperationKey = "second" }, Token);
        Assert.Equal(first.Id, (await service.GetAsync("FND-0001", Token))!.Id);
        Assert.Equal(second.Id, (await service.GetAsync("FND-0002", Token))!.Id);

        Assert.Equal(first.Id, (await service.RegisterAsync(Request, Token)).Id);
        Assert.Null(await service.GetAsync("FND-0003", Token));
    }

    [Fact, Trait("Requirement", "finding-revision-integrity")]
    public async Task RegisterAsync_ReusedArtifactIdentity_RejectsChangesAndKeepsOriginalBytes()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var service = new FindingService(repository);
        var committed = await service.RegisterAsync(Request, Token);
        var conflict = Request with { OperationKey = "different", ReportBase64 = "" };

        await Assert.ThrowsAsync<ArgumentException>(() => service.RegisterAsync(conflict, Token).AsTask());
        var loaded = await service.GetAsync(committed.Id, Token);
        Assert.Equal(new byte[] { 97, 13, 10 }, loaded!.Detail!.CurrentRevision.ReportBytes);
        Assert.Equal(Request.Validate().Revision.Digest, loaded.Detail.CurrentRevision.Digest);
        Assert.Equal(" exact ", loaded.OperationKey);
        Assert.Single(await service.QueryAsync(null, Token));
    }

    [Fact, Trait("Requirement", "finding-evidence-roundtrip")]
    public async Task GetAsync_PreservesOrderedEvidenceAndAbsentVersusEmpty()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var service = new FindingService(repository);
        var request = Request with
        {
            ReportBase64 = "",
            BlockMetadata = "",
            OptionalEvidence = new(new("Reporter", "", "subject"), CodeExcerpts: [],
                ReproductionReport: new("Plan", [new("Blocked", Output: "")]),
                Citations: [new("First", Captures: [new("B"), new("A")]), new("Second", Captures: [])])
        };
        var registered = await service.RegisterAsync(request, Token);

        var revision = (await service.GetAsync(registered.Id, Token))!.Detail!.CurrentRevision;
        Assert.Empty(revision.ReportBytes);
        Assert.Equal("", revision.BlockMetadata);
        Assert.Equal(request.Validate().Revision.Digest, revision.Digest);
        Assert.Equal("", revision.OptionalEvidence.Reporter!.Initials);
        Assert.Empty(revision.OptionalEvidence.CodeExcerpts!);
        Assert.Null(revision.OptionalEvidence.ReproductionReport!.Verification);
        Assert.Equal("Blocked", Assert.Single(revision.OptionalEvidence.ReproductionReport.ExecutionRuns!).Outcome);
        var citations = revision.OptionalEvidence.Citations!;
        Assert.Equal(new[] { "First", "Second" }, citations.Select(x => x.Reference));
        Assert.Equal(new[] { "B", "A" }, citations[0].Captures!.Select(x => x.Passage));
        Assert.Empty(citations[1].Captures!);
    }

    [Fact, Trait("Requirement", "finding-revision-transition")]
    public async Task ReviseAsync_KeepsInitialEvidenceAndDoesNotRewriteAnExactReplay()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var service = new FindingService(repository);
        var registered = await service.RegisterAsync(Request, Token);
        var next = (Request with { RevisionId = "r2", Title = "Next", ReportBase64 = "" }).Validate().Revision;

        Assert.True(await repository.ReviseAsync(registered.Id, next, Later, Token));
        Assert.False(await repository.ReviseAsync(registered.Id, next, Later.AddMinutes(1), Token));

        var result = (await service.GetAsync(registered.Id, Token))!;
        Assert.Equal("r1", result.Detail!.InitialRevision.RevisionId);
        Assert.Equal(new byte[] { 97, 13, 10 }, result.Detail.InitialRevision.ReportBytes);
        Assert.Equal("r2", result.Detail.CurrentRevision.RevisionId);
        Assert.True(Later.EqualsExact(result.Detail.UpdatedAt));
        Assert.Empty(await service.QueryAsync("First", Token));
        Assert.Equal(registered.Id, Assert.Single(await service.QueryAsync("next", Token)).Id);
        Assert.Equal(registered, await service.RegisterAsync(Request, Token));
    }

    [Fact, Trait("Requirement", "finding-revision-transition")]
    public async Task SaveChangesAsync_StaleVersionRejectsSecondWriter()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var finding = await new FindingService(repository).RegisterAsync(Request, Token);
        await using var first = Context(directory);
        await using var second = Context(directory);
        var current = await first.Set<FindingRow>().FindAsync(finding.Id);
        var stale = await second.Set<FindingRow>().FindAsync(finding.Id);
        current!.Version++;
        stale!.Version++;
        await first.SaveChangesAsync(Token);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(Token));
    }

    [Fact, Trait("Requirement", "finding-storage-constraints")]
    public async Task SaveChangesAsync_ForeignKeysRejectCrossRepositoryPointers()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        await new FindingService(repository).RegisterAsync(Request, Token);
        await using var db = Context(directory);
        await db.Database.OpenConnectionAsync(Token);
        using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA foreign_keys";
        Assert.Equal(1L, await command.ExecuteScalarAsync(Token));

        db.Add(new FindingRow
        {
            FindingId = "invalid",
            OwnerReference = "owner",
            OriginKind = "direct",
            RepositoryKey = "another-repo",
            InitialRevisionId = "r1",
            CurrentRevisionId = "r1"
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Token));
        Assert.Equal(787, Assert.IsType<SqliteException>(error.InnerException).SqliteExtendedErrorCode);
    }

    [Fact, Trait("Requirement", "finding-detail-integrity")]
    public async Task GetAsync_RoundTripsAcceptedDomainFindingAndRejectsCorruptEvidence()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var initial = Request.Validate().Revision;
        var current = (Request with
        {
            RevisionId = "r2",
            EvidenceSchemaVersion = 2,
            OptionalEvidence = new(
                CodeExcerpts: [new(new("source", "commit", "file.cs", "3-5"), "exact excerpt", "excerpt-1")],
                ClaimAssessment: "assessed",
                ChainOfEvents: [new("first", "excerpt-1"), new("then second")],
                ReproductionReport: new("verify", Verification:
                    [new("observation", "repo", "r1", "source", "commit", "observed",
                        Location: new("source", "commit", "file.cs"), RecordedAt: Later, SuppliedAuthority: "reviewer")]))
        }).Validate().Revision;
        var flag = Flag.Raise(new("flag"), new("accepted-owner"), initial, Later.AddHours(-1), "raiser");
        var finding = flag.Accept(new("accepted-finding"), new("accept"), "decider", Later).InitialFinding
            .Revise(current, Later.AddMinutes(1));
        finding = finding
            .AddNote(new("second"), "First note body", Later.AddMinutes(2))
            .AddNote(new("first"), "Second note body", Later.AddMinutes(3), new(new("repo"), "commit", "src/example.cs"));

        await using var db = Context(directory);
        await FindingSqlRepository.AddFindingAsync(db, finding, Token);
        await db.SaveChangesAsync(Token);

        var loaded = (await repository.GetAsync(finding.Id.Value, Token))!;
        var detail = loaded.Detail!;
        Assert.Null(loaded.OperationKey);
        Assert.Equal(finding.Owner.Value, detail.OwnerReference);
        Assert.Equal("accepted_flag", detail.Origin);
        Assert.Equal(flag.Id.Value, detail.SourceFlagId);
        Assert.True(finding.CreatedAt.EqualsExact(loaded.RegisteredAt));
        Assert.True(finding.UpdatedAt.EqualsExact(detail.UpdatedAt));
        Assert.Equal(new[] { "second", "first" }, detail.Notes.Select(note => note.Id));
        Assert.Equal("First note body", detail.Notes[0].Body);
        Assert.Null(detail.Notes[0].Placement);
        Assert.Equal("src/example.cs", detail.Notes[1].Placement!.Path);
        Assert.True(Later.AddMinutes(3).EqualsExact(detail.Notes[1].CreatedAt));
        Assert.True(Later.AddMinutes(3).EqualsExact(detail.Notes[1].UpdatedAt));
        Assert.Equal(initial.Reference.RevisionId.Value, detail.InitialRevision.RevisionId);
        Assert.Equal(initial.Digest, detail.InitialRevision.Digest);
        Assert.Equal(current.Reference.RevisionId.Value, detail.CurrentRevision.RevisionId);
        Assert.Equal(current.Digest, detail.CurrentRevision.Digest);
        Assert.Equal(current.SchemaVersion, detail.CurrentRevision.EvidenceSchemaVersion);
        var evidence = detail.CurrentRevision.OptionalEvidence;
        Assert.Equal("excerpt-1", Assert.Single(evidence.CodeExcerpts!).Id);
        Assert.Equal(new[] { new ChainOfEventsStepPayload("first", "excerpt-1"), new("then second") }, evidence.ChainOfEvents);
        Assert.Equal(current.Content, evidence.ToContent(detail.CurrentRevision.Title,
            detail.CurrentRevision.ShortDescription, detail.CurrentRevision.Severity));
        Assert.True(Later.EqualsExact(Assert.Single(evidence.ReproductionReport!.Verification!).RecordedAt!.Value));

        await db.Database.ExecuteSqlRawAsync("UPDATE content_revisions SET report_bytes = X'620D0A' WHERE revision_id = 'r2'", Token);

        var error = await Assert.ThrowsAsync<McpException>(() => repository.GetAsync(finding.Id.Value, Token).AsTask());
        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    [Fact, Trait("Requirement", "finding-write-recovery")]
    public async Task RegisterAsync_CancelledOrBusyWriterLeavesNoPartialRows()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var service = new FindingService(repository);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.RegisterAsync(Request, new CancellationToken(true)).AsTask());

        await using var db = Context(directory);
        await db.Database.OpenConnectionAsync(Token);
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        var error = await Assert.ThrowsAsync<McpException>(() => service.RegisterAsync(Request, Token).AsTask());
        Assert.StartsWith("MOD101:", error.Message);
        transaction.Rollback();

        Assert.Empty(await service.QueryAsync(null, Token));
        Assert.Equal(0, await db.Set<RevisionRow>().CountAsync(Token));
        Assert.Equal(0, await db.Set<RegistrationReceiptRow>().CountAsync(Token));
    }

    [Fact, Trait("Requirement", "finding-write-recovery")]
    public async Task RegisterAsync_CommitFailureReportsUncertainOutcomeAndAllowsReplay()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var service = new FindingService(repository);
        await using var db = Context(directory);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE commit_probe (revision_id TEXT REFERENCES findings(finding_id) DEFERRABLE INITIALLY DEFERRED);
            CREATE TRIGGER fail_commit AFTER INSERT ON finding_registration_receipts
            BEGIN
                INSERT INTO commit_probe VALUES ('absent');
            END;
            """, Token);

        var error = await Assert.ThrowsAsync<McpException>(() => service.RegisterAsync(Request, Token).AsTask());
        Assert.StartsWith("MOD102:", error.Message);
        Assert.Empty(await service.QueryAsync(null, Token));
        Assert.Equal(0, await db.Set<RevisionRow>().CountAsync(Token));
        Assert.Equal(0, await db.Set<RegistrationReceiptRow>().CountAsync(Token));
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_commit", Token);

        var registered = await service.RegisterAsync(Request, Token);
        Assert.Equal(registered, await service.RegisterAsync(Request, Token));
    }

    [Fact, Trait("Requirement", "finding-query-bound")]
    public async Task QueryAsync_CapsResultsAndOrdersByInstantThenIdentity()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var finding = await new FindingService(repository).RegisterAsync(Request, Token);
        await using var db = Context(directory);
        for (var index = 0; index < 102; index++)
        {
            db.Add(new FindingRow
            {
                FindingId = $"test-{index:D3}",
                OwnerReference = "owner",
                OriginKind = "direct",
                RepositoryKey = "repo",
                InitialRevisionId = "r1",
                CurrentRevisionId = "r1",
                CreatedUtcTicks = Later.UtcTicks,
                UpdatedUtcTicks = Later.UtcTicks,
                CreatedOffsetMinutes = (short)Later.Offset.TotalMinutes
            });
        }
        await db.SaveChangesAsync(Token);

        var matches = await repository.QueryAsync(" first ", Token);
        Assert.Equal(100, matches.Count);
        Assert.Equal(Enumerable.Range(0, 100).Select(i => $"test-{i:D3}"), matches.Select(x => x.Id));
        Assert.All(matches, match => Assert.True(Later.EqualsExact(match.RegisteredAt)));
        Assert.DoesNotContain(matches, match => match.Id == finding.Id);
    }

    [Fact, Trait("Requirement", "finding-legacy-database")]
    public async Task InitializeAsync_LegacySchemaFailsWithRecoveryPathAndLeavesDataIntact()
    {
        using var directory = new TemporaryDirectory();
        await using var db = Context(directory);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE findings (id TEXT PRIMARY KEY, operation_key TEXT NOT NULL);
            INSERT INTO findings VALUES ('legacy', 'original');
            """, Token);
        var repository = new FindingSqlRepository(new ContextFactory(directory));

        var error = await Assert.ThrowsAsync<LegacyFindingsDatabaseException>(() => repository.InitializeAsync(Token).AsTask());

        Assert.Contains("Legacy Findings database", error.Message);
        Assert.Equal("original", await db.Database.SqlQueryRaw<string>("SELECT operation_key AS Value FROM findings").SingleAsync(Token));
    }

    private static async Task<FindingSqlRepository> OpenAsync(TemporaryDirectory directory)
    {
        var repository = new FindingSqlRepository(new ContextFactory(directory));
        await repository.InitializeAsync(Token);
        return repository;
    }

    private static FindingsDbContext Context(TemporaryDirectory directory) => new ContextFactory(directory).CreateDbContext();

    private sealed class ContextFactory(TemporaryDirectory directory) : IDbContextFactory<FindingsDbContext>
    {
        public FindingsDbContext CreateDbContext()
        {
            var connection = new SqliteConnectionStringBuilder(FindingsDatabase.ConnectionString(
                Path.Combine(directory.Path, "findings.db"))) { DefaultTimeout = 1 };
            return new(new DbContextOptionsBuilder<FindingsDbContext>().UseSqlite(connection.ToString()).Options);
        }
    }
}
