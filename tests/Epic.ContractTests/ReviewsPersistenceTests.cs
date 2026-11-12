using Epic.Reviews.Data.Sql;
using Epic.Reviews.Contracts;
using FindingDetail = Epic.Reviews.FindingDetail;
using Severity = Epic.Reviews.Domain.Severity;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using System.Data.Common;
using System.Text.Json;
using Epic.Workspace.Domain;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using DomainFinding = Epic.Reviews.Domain.Finding;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ModelContextProtocol;
using Xunit;

namespace Epic.ContractTests;

[Trait("Boundary", "Contract")]
public sealed class ReviewsPersistenceTests
{
    private static readonly CancellationToken Token = CancellationToken.None;
    private static readonly RegisterFinding Request = new(" exact ", "First", "Description", "owner",
        "repo", "r1", 1, "High", "YQ0K", FixtureIds.Repository);
    private static readonly DateTimeOffset Later = new(2099, 1, 1, 9, 30, 0, TimeSpan.FromHours(5.5));

    [Fact, Trait("Requirement", "finding-generated-schema")]
    public async Task GenerateDatabase_MatchesTheFindingModelAndLeavesTheTablesEmpty()
    {
        using var directory = new TemporaryDirectory();
        await using var db = Context(directory);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.NotNull(db.Model.FindEntityType(typeof(DomainFinding)));
        Assert.NotNull(db.Model.FindEntityType(typeof(Flag)));
        Assert.NotNull(db.Model.FindEntityType(typeof(FlagDecision)));
        Assert.DoesNotContain(db.Model.GetEntityTypes(), entity => new[] { "FindingRow", "FlagRow", "FlagDecisionRow" }.Contains(entity.ClrType.Name));

        await EpicDatabaseMigrator.ApplyAsync(db.Database.GetDbConnection().DataSource, Token);

        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync(Token));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        Assert.Empty(await db.Set<DomainFinding>().ToListAsync(Token));
        Assert.Empty(await db.Set<Note>().ToListAsync(Token));
        Assert.Empty(await db.Set<ConcernContentRevision>().ToListAsync(Token));
        Assert.Empty(await db.Set<RegistrationReceiptRow>().ToListAsync(Token));
    }


    [Fact, Trait("Requirement", "finding-pull-request-link")]
    public async Task RegisterAsync_PersistsAnExternalPullRequestAndKeepsItsForkAndDraftState()
    {
        using var directory = new TemporaryDirectory();
        var repository = await OpenAsync(directory);
        var service = new FindingService(repository);
        var target = new Epic.Reviews.Domain.PullRequests.PullRequestRepository("github", "organization", "native-target");
        var source = new Epic.Reviews.Domain.PullRequests.PullRequestRepository("github", "fork-owner", "native-source");
        var observation = new Epic.Reviews.Domain.PullRequests.PullRequest(target, null, "change/A-21", source,
            "refs/heads/topic", "refs/heads/main", "Changes", "open", true, null, null, null,
            new Uri("https://example.test/review/change-A-21"), Later);
        var request = Request with { PullRequest = PullRequestPayload.FromDomain(observation) };
        var registered = await service.RegisterAsync(request, Token);

        var loaded = (await service.GetAsync(registered.Id, Token))!.Detail!.PullRequest!;
        Assert.Equal("external:change/A-21", loaded.Reference);
        Assert.Equal(new PullRequestRepositoryPayload("github", "organization", "native-target"), loaded.TargetRepository);
        Assert.Equal(new PullRequestRepositoryPayload("github", "fork-owner", "native-source"), loaded.SourceRepository);
        Assert.Equal("refs/heads/main", loaded.TargetRefName);
        Assert.Equal("open", loaded.Status);
        Assert.True(loaded.IsDraft);
        Assert.Null(loaded.CreatedBy);
        Assert.Equal(Later.ToUniversalTime(), loaded.ObservedAtUtc);
        Assert.Equal(observation.WebUrl, loaded.WebUrl);
        Assert.Equal(registered.Id, (await service.RegisterAsync(request, Token)).Id);
        await Assert.ThrowsAsync<ArgumentException>(() => service.RegisterAsync(Request, Token).AsTask());
    }

    [Fact, Trait("Requirement", "finding-pull-request-link")]
    public async Task RegisterAsync_UpdatesSharedPullRequestFromNewerObservationsAndEnrichesEqualObservations()
    {
        using var directory = new TemporaryDirectory();
        var service = new FindingService(await OpenAsync(directory));
        var target = new PullRequestRepository("github", "organization", "native-target");
        var fork = new PullRequestRepository("github", "fork-owner", "native-source");
        var forkPayload = new PullRequestRepositoryPayload("github", "fork-owner", "native-source");

        var first = await Register("first", Observe(Later, "Initial", null));
        await Register("equal", Observe(Later, "Same time", fork));
        var enriched = (await service.GetAsync(first.Id, Token))!.Detail!.PullRequest!;
        Assert.Equal("Initial", enriched.Title);
        Assert.Equal(forkPayload, enriched.SourceRepository);

        var newer = Later.AddHours(1);
        var latest = await Register("newer", Observe(newer, "Latest", fork));
        await Register("older", Observe(Later, "Older", null));

        var retained = (await service.GetAsync(first.Id, Token))!.Detail!.PullRequest!;
        Assert.Equal("Latest", retained.Title);
        Assert.Equal(newer.ToUniversalTime(), retained.ObservedAtUtc);
        Assert.Equal(forkPayload, retained.SourceRepository);
        Assert.Equal("Latest", (await service.GetAsync(latest.Id, Token))!.Detail!.PullRequest!.Title);
        await using var db = Context(directory);
        Assert.Equal(1, await db.Set<PullRequest>().CountAsync(Token));

        ValueTask<Epic.Reviews.Finding> Register(string operation, PullRequest observation) =>
            service.RegisterAsync(Request with { OperationKey = operation, PullRequest = PullRequestPayload.FromDomain(observation) }, Token);

        PullRequest Observe(DateTimeOffset time, string title, PullRequestRepository? source) =>
            new(target, 21, null, source, "refs/heads/topic", null, title, "open", false, null, null, null, null, time);
    }

    [Theory, Trait("Requirement", "finding-pull-request-link")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RegisterAsync_MatchesResolvedHostedIdentityWithoutParsingOpaqueLocator(bool hasIdentity)
    {
        using var directory = new TemporaryDirectory();
        var service = new FindingService(await OpenAsync(directory));
        var repositoryId = FixtureIds.Repository.ToString("D");
        var organization = Guid.NewGuid();
        var provider = new ProviderConnection(Guid.NewGuid(), organization, RemoteProvider.GitHub, new Uri("https://api.github.com"));
        var target = new PullRequestRepository("github", "acme", "native-billing");
        var repository = new GitRepository(FixtureIds.Repository, organization);
        var remote = repository.LinkHostedRemote(new Uri("https://github.com/acme/billing.git"), provider, "acme/billing", new(target.Provider, target.Organization, target.NativeRepositoryId));
        var hosted = remote.HostedTarget!;
        await using var db = Context(directory);
        db.InsertRepository(repositoryId, organization.ToString("D"), "GitHub");
        db.InsertProvider(provider.Id.ToString("D"), organization.ToString("D"), provider.Provider.ToString(), provider.ServiceUrl.AbsoluteUri);
        db.InsertRemote(repositoryId, 0, organization.ToString("D"), remote.CloneUrl.AbsoluteUri,
            hosted.ConnectionId.ToString("D"), hosted.RepositoryLocator, hasIdentity ? JsonSerializer.Serialize(hosted.Identity) : null);

        await Assert.ThrowsAsync<ArgumentException>(() => Register(new("ado", target.Organization, target.NativeRepositoryId)));
        await Assert.ThrowsAsync<ArgumentException>(() => Register(new(target.Provider, "other", target.NativeRepositoryId)));
        await Assert.ThrowsAsync<ArgumentException>(() => Register(new(target.Provider, target.Organization, "other")));
        Assert.Empty(await db.Set<PullRequest>().ToListAsync(Token));
        if (hasIdentity)
        {
            var finding = await Register(target);
            Assert.Equal(PullRequestPayload.FromDomain(Observe(target)), (await service.GetAsync(finding.Id, Token))!.Detail!.PullRequest);
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(() => Register(target));
        }

        Task<Epic.Reviews.Finding> Register(PullRequestRepository identity) =>
            service.RegisterAsync(Request with { PullRequest = PullRequestPayload.FromDomain(Observe(identity)) }, Token).AsTask();

        PullRequest Observe(PullRequestRepository identity) =>
            new(identity, 42, null, null, null, null, "Change", "open", false, null, null, null, null, Later);
    }

    [Fact, Trait("Requirement", "finding-repository-scope")]
    public async Task RegisterAsync_ResolvesExplicitRepositoryAcrossCollidingShortNames()
    {
        using var directory = new TemporaryDirectory();
        var service = new FindingService(await OpenAsync(directory));
        await using var db = Context(directory);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        db.InsertRepository(first.ToString("D"), Guid.NewGuid().ToString("D"), "Unknown", "repo");
        db.InsertRepository(second.ToString("D"), Guid.NewGuid().ToString("D"), "Unknown", "repo");

        await Assert.ThrowsAsync<ArgumentException>(() => service.RegisterAsync(Request with { RepositoryId = Guid.Empty }, Token).AsTask());
        var left = await service.RegisterAsync(Request with { RepositoryId = first }, Token);
        var right = await service.RegisterAsync(Request with { OperationKey = "other", RepositoryId = second, ReportBase64 = "" }, Token);
        var rows = await db.Set<DomainFinding>().AsNoTracking().Select(row => new { row.Id, RepositoryId = EF.Property<string>(row, "RepositoryId") }).ToDictionaryAsync(row => row.Id.Value, row => row.RepositoryId, Token);
        Assert.Equal(first.ToString("D"), rows[left.Id]);
        Assert.Equal(second.ToString("D"), rows[right.Id]);
        Assert.Equal(2, await db.Set<ConcernContentRevision>().CountAsync(Token));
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
        var current = await first.Set<DomainFinding>().FindAsync(new FindingId(finding.Id));
        var stale = await second.Set<DomainFinding>().FindAsync(new FindingId(finding.Id));
        first.Entry(current!).Property<long>("Version").CurrentValue++;
        second.Entry(stale!).Property<long>("Version").CurrentValue++;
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

        await SqliteFindingStorageService.AddFindingAsync(db,
            DomainFinding.CreateDirect(new("invalid"), new("owner"), Request.Validate().Revision, Later), Token, "another-repo");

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
        db.InsertRepository(FixtureIds.Repository.ToString("D"), Guid.Empty.ToString("D"), "Local");
        await StageFlagAsync(db, flag.Accept(new("accepted-finding"), new("accept"), "decider", Later).Flag,
            FixtureIds.Repository.ToString("D"));
        await SqliteFindingStorageService.AddFindingAsync(db, finding, Token, FixtureIds.Repository.ToString("D"));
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

        await db.Database.ExecuteSqlRawAsync("UPDATE ContentRevisions SET ReportBytes = X'620D0A' WHERE RevisionId = 'r2'", Token);

        var error = await Assert.ThrowsAsync<FindingStorageException>(() => repository.GetAsync(finding.Id.Value, Token).AsTask());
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
        var error = await Assert.ThrowsAsync<FindingStorageException>(() => service.RegisterAsync(Request, Token).AsTask());
        Assert.Equal(FindingStorageFailure.Unavailable, error.Failure);
        transaction.Rollback();

        Assert.Empty(await service.QueryAsync(null, Token));
        Assert.Equal(0, await db.Set<ConcernContentRevision>().CountAsync(Token));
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
            CREATE TABLE commit_probe (revision_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
            CREATE TRIGGER fail_commit AFTER INSERT ON FindingRegistrationReceipts
            BEGIN
                INSERT INTO commit_probe VALUES ('absent');
            END;
            """, Token);

        var error = await Assert.ThrowsAsync<FindingStorageException>(() => service.RegisterAsync(Request, Token).AsTask());
        Assert.Equal(FindingStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Empty(await service.QueryAsync(null, Token));
        Assert.Equal(0, await db.Set<ConcernContentRevision>().CountAsync(Token));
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
        var repositoryId = await db.Set<DomainFinding>().Select(row => EF.Property<string>(row, "RepositoryId")).SingleAsync(Token);
        for (var index = 0; index < 102; index++)
        {
            await SqliteFindingStorageService.AddFindingAsync(db, DomainFinding.CreateDirect(new($"test-{index:D3}"),
                new("owner"), Request.Validate().Revision, Later), Token, repositoryId);
        }
        await db.SaveChangesAsync(Token);

        var matches = await repository.QueryAsync(" first ", Token);
        Assert.Equal(100, matches.Count);
        Assert.Equal(Enumerable.Range(0, 100).Select(i => $"test-{i:D3}"), matches.Select(x => x.Id));
        Assert.All(matches, match => Assert.True(Later.EqualsExact(match.RegisteredAt)));
        Assert.DoesNotContain(matches, match => match.Id == finding.Id);
    }

    [Theory, Trait("Requirement", "database-schema-lineage")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializeAsync_UnrecognizedSchemaFailsWithRecoveryPathAndLeavesDataIntact(bool withHistory)
    {
        using var directory = new TemporaryDirectory();
        await using var db = Context(directory);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE findings (id TEXT PRIMARY KEY, operation_key TEXT NOT NULL);
            INSERT INTO findings VALUES ('legacy', 'original');
            """, Token);
        if (withHistory)
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE __EFMigrationsHistory (MigrationId TEXT PRIMARY KEY, ProductVersion TEXT NOT NULL);
                INSERT INTO __EFMigrationsHistory VALUES ('20261103082744_InitialFindings', '11.0');
                """, Token);
        }

        var error = await Assert.ThrowsAsync<SqliteSchemaException>(() =>
            EpicDatabaseMigrator.ApplyAsync(db.Database.GetDbConnection().DataSource, Token).AsTask());

        Assert.Contains("Unsupported Epic database schema", error.Message);
        Assert.Equal("original", await db.Database.SqlQueryRaw<string>("SELECT operation_key AS Value FROM findings").SingleAsync(Token));
        Assert.Empty(await db.Database.SqlQueryRaw<string>(
            "SELECT name AS Value FROM sqlite_schema WHERE name IN ('__EFMigrationsLock', 'BoundedContexts', 'Indexes')").ToListAsync(Token));
    }

    [Fact, Trait("Requirement", "flag-decision-provenance")]
    public async Task DbContext_RoundTripsDomainDismissalWithItsOperationReasonAndOffsets()
    {
        using var directory = new TemporaryDirectory();
        await OpenAsync(directory);
        var raisedAt = Later.AddHours(-1);
        var dismissed = Flag.Raise(new("dismissed"), new("owner"), Request.Validate().Revision, raisedAt, "raiser")
            .Dismiss(new("dismiss-operation"), "reviewer", Later, "Retained reason");
        await using (var db = Context(directory))
        {
            db.InsertRepository(FixtureIds.Repository.ToString("D"), Guid.Empty.ToString("D"), "Local");
            await StageFlagAsync(db, dismissed, FixtureIds.Repository.ToString("D"));
            await db.SaveChangesAsync(Token);
        }
        await using var reopened = Context(directory);
        var retained = await reopened.Set<Flag>().Include(x => x.Decision).Include(x => x.DraftContentRevision).SingleAsync(Token);
        Assert.Equal(FlagState.Dismissed, retained.State);
        Assert.True(raisedAt.EqualsExact(retained.RaisedAt));
        Assert.Equal(dismissed.Decision, retained.Decision);
        Assert.Equal("dismiss-operation", retained.Decision!.OperationKey.Value);
        Assert.Equal("Retained reason", retained.Decision.Reason);
        Assert.True(Later.EqualsExact(retained.Decision.DecidedAt));
        Assert.True(dismissed.DraftContentRevision.HasSameContent(retained.DraftContentRevision));
    }

    [Fact, Trait("Requirement", "labs-workspace-findings")]
    public async Task WorkspaceReviewCatalog_ReadsOneSnapshotWhenAFlagIsAcceptedBetweenQueries()
    {
        using var directory = new TemporaryDirectory();
        await OpenAsync(directory);
        var repositoryId = FixtureIds.Repository.ToString("D");
        var workspaceId = Guid.NewGuid();
        var organizationId = Guid.NewGuid().ToString("D");
        var original = Request.Validate().Revision;
        var legacySeverity = ReviewJson.Read<Severity>("""{"Value":"major"}""");
        var revision = new ConcernContentRevision(original.Reference, original.SchemaVersion,
            new(original.Content.Title, original.Content.ShortDescription, legacySeverity), original.GetReportBytes());
        var flag = Flag.Raise(new("concurrent-flag"), new("owner"), revision, Later.AddHours(-1), "raiser");
        await using (var db = Context(directory))
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode = WAL", Token);
            db.InsertWorkspace(workspaceId.ToString("D"), organizationId, "workspace", "Workspace");
            db.InsertRepository(repositoryId, organizationId, "Local");
            db.InsertCheckout(repositoryId, workspaceId.ToString("D"), organizationId, "Repo", "REPO", null);
            await StageFlagAsync(db, flag, repositoryId);
            db.Add(new FlagDisplayNumber(flag.Id));
            await db.SaveChangesAsync(Token);
        }

        var review = new FlagDecisionService(new SqliteFlagDecisionStorageService(new ContextFactory(directory)), new FixedClock(Later));
        var accept = new AcceptBeforeFlagsQuery(async token => (await review.DecideAsync(new(workspaceId, flag.Id.Value, FlagVerdict.Accepted, "decider"), token)).FindingId);
        var catalog = new SqliteReviewQueryService(new ContextFactory(directory, accept));

        var before = await catalog.ReadAsync(new(workspaceId), Token);
        Assert.NotNull(accept.FindingId);
        Assert.Empty(before.Findings.Items);
        var raised = Assert.Single(before.Flags.Items);
        Assert.Equal(FlagStatus.Raised, raised.Status);
        Assert.Equal(ReviewSeverity.Medium, raised.Revision.Severity);
        Assert.Null(raised.Decision);

        var after = await catalog.ReadAsync(new(workspaceId), Token);
        var finding = Assert.Single(after.Findings.Items);
        Assert.Equal(accept.FindingId, finding.Id);
        Assert.Equal(ReviewSeverity.Medium, finding.Revision.Severity);
        await using var retained = Context(directory);
        var stored = Assert.Single(await retained.Set<ConcernContentRevision>().ToListAsync(Token));
        Assert.Equal("major", stored.Content.Severity.Value);
        Assert.Equal(revision.Digest, stored.Digest);
        Assert.Equal(accept.FindingId, Assert.Single(after.Flags.Items).Decision!.FindingId);
        Assert.Equal(FlagStatus.Accepted, Assert.Single(after.Flags.Items).Status);
    }

    private static async Task StageFlagAsync(EpicDbContext db, Flag flag, string repositoryId)
    {
        var revision = await SqliteFindingStorageService.AdmitRevisionAsync(db, repositoryId, flag.DraftContentRevision, Token);
        var entry = db.Entry(flag);
        entry.Property("RepositoryId").CurrentValue = repositoryId;
        entry.Property("RevisionId").CurrentValue = revision.Reference.RevisionId.Value;
        entry.Reference(x => x.DraftContentRevision).CurrentValue = revision;
        if (flag.Decision is { } decision)
        {
            var retained = db.Entry(decision);
            retained.Property("FlagId").CurrentValue = flag.Id;
            retained.Property("RepositoryId").CurrentValue = repositoryId;
            retained.Property("ReviewedRevisionId").CurrentValue = revision.Reference.RevisionId.Value;
        }
        db.Add(flag);
    }

    private static async Task<SqliteFindingStorageService> OpenAsync(TemporaryDirectory directory)
    {
        var repository = new SqliteFindingStorageService(new ContextFactory(directory));
        await EpicDatabaseMigrator.ApplyAsync(Path.Combine(directory.Path, "reviews.db"), Token);
        return repository;
    }

    private static EpicDbContext Context(TemporaryDirectory directory) => new ContextFactory(directory).CreateDbContext();

    private sealed class ContextFactory(TemporaryDirectory directory, DbCommandInterceptor? interceptor = null) : IDbContextFactory<EpicDbContext>, IDbContextFactory<ReviewsDbContext>
    {
        ReviewsDbContext IDbContextFactory<ReviewsDbContext>.CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<ReviewsDbContext>().UseSqlite(EpicDatabase.ConnectionString(Path.Combine(directory.Path, "reviews.db")));
            if (interceptor is not null) options.AddInterceptors(interceptor);
            return new(options.Options);
        }

        public EpicDbContext CreateDbContext()
        {
            var connection = new SqliteConnectionStringBuilder(EpicDatabase.ConnectionString(
                Path.Combine(directory.Path, "reviews.db"))) { DefaultTimeout = 1 };
            var options = new DbContextOptionsBuilder<EpicDbContext>().UseSqlite(connection.ToString());
            if (interceptor is not null) options.AddInterceptors(interceptor);
            return new(options.Options);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class AcceptBeforeFlagsQuery(Func<CancellationToken, Task<string?>> accept) : DbCommandInterceptor
    {
        private int flagQueries;
        internal string? FindingId { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            // A concurrent acceptance between the two pages must not split their committed state.
            if (command.CommandText.Contains("FROM Flags f JOIN FlagDisplayNumbers", StringComparison.Ordinal) && ++flagQueries == 1)
                FindingId = await accept(cancellationToken);
            return result;
        }
    }
}
