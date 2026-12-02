using System.Data.Common;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Findings;
using Epic.Testing;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ModelContextProtocol;
using Xunit;
using DomainFinding = Epic.Reviews.Domain.Finding;
using FindingDetail = Epic.Reviews.Contracts.Findings.FindingDetailResponse;
using Severity = Epic.Reviews.Domain.Severity;

namespace Epic.ContractTests;

[Trait("Boundary", "Contract")]
public sealed class ReviewsPersistenceTests
{
    private static readonly CancellationToken Token = CancellationToken.None;
    private static readonly RegisterFindingRequest Request = new(" exact ", "First", "Description", "owner",
        "repo", "r1", 1, "High", "YQ0K", FixtureIds.Repository);
    private static readonly DateTimeOffset Later = new(2099, 1, 1, 9, 30, 0, TimeSpan.FromHours(5.5));

    [Fact, Trait("Requirement", "finding-generated-schema")]
    public async Task GenerateDatabase_MatchesTheFindingModelAndLeavesTheTablesEmpty()
    {
        using var directory = new TemporaryDirectory();
        await using EpicDbContext db = Context(directory);
        Assert.False(db.Database.HasPendingModelChanges());
        // The model maps persistence rows. The immutable aggregates are rebuilt from them and are never tracked.
        string[] mapped = db.Model.GetEntityTypes().Select(entity => entity.ClrType.FullName!).ToArray();
        Assert.Contains("Epic.Reviews.Data.Sql.Rows.FindingRow", mapped);
        Assert.Contains("Epic.Reviews.Data.Sql.Rows.FlagRow", mapped);
        Assert.Contains("Epic.Reviews.Data.Sql.Rows.FlagDecisionRow", mapped);
        Assert.DoesNotContain(mapped, name => name.StartsWith("Epic.Reviews.Domain.", StringComparison.Ordinal));

        await EpicDatabaseMigrator.ApplyAsync(db.Database.GetDbConnection().DataSource, Token);

        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync(Token));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        Assert.Equal(0, await CountAsync(db, "Findings"));
        Assert.Equal(0, await CountAsync(db, "FindingNotes"));
        Assert.Equal(0, await CountAsync(db, "ContentRevisions"));
        Assert.Equal(0, await CountAsync(db, "FindingRegistrationReceipts"));
    }


    [Fact, Trait("Requirement", "finding-pull-request-link")]
    public async Task RegisterAsync_PersistsAnExternalPullRequestAndKeepsItsForkAndDraftState()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        var target = new Epic.Reviews.Domain.PullRequests.PullRequestRepository("github", "organization", "native-target");
        var source = new Epic.Reviews.Domain.PullRequests.PullRequestRepository("github", "fork-owner", "native-source");
        var observation = new Epic.Reviews.Domain.PullRequests.PullRequest(target, null, "change/A-21", source,
            "refs/heads/topic", "refs/heads/main", "Changes", "open", true, null, null, null,
            new Uri("https://example.test/review/change-A-21"), Later);
        RegisterFindingRequest request = Request with { PullRequest = PullRequestPayloadMapper.FromDomain(observation) };
        Reviews.Contracts.Findings.FindingResponse registered = await service.RegisterAsync(request, Token);

        PullRequestPayload loaded = (await service.GetAsync(registered.Id, Token))!.Detail!.PullRequest!;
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
        await Assert.ThrowsAsync<ReviewConflictException>(() => service.RegisterAsync(Request, Token).AsTask());
    }

    [Fact, Trait("Requirement", "finding-pull-request-link")]
    public async Task RegisterAsync_UpdatesSharedPullRequestFromNewerObservationsAndEnrichesEqualObservations()
    {
        using var directory = new TemporaryDirectory();
        var service = new FindingService(await OpenAsync(directory), ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        var target = new PullRequestRepository("github", "organization", "native-target");
        var fork = new PullRequestRepository("github", "fork-owner", "native-source");
        var forkPayload = new PullRequestRepositoryPayload("github", "fork-owner", "native-source");

        Reviews.Contracts.Findings.FindingResponse first = await Register("first", Observe(Later, "Initial", null));
        await Register("equal", Observe(Later, "Same time", fork));
        PullRequestPayload enriched = (await service.GetAsync(first.Id, Token))!.Detail!.PullRequest!;
        Assert.Equal("Initial", enriched.Title);
        Assert.Equal(forkPayload, enriched.SourceRepository);

        DateTimeOffset newer = Later.AddHours(1);
        Reviews.Contracts.Findings.FindingResponse latest = await Register("newer", Observe(newer, "Latest", fork));
        await Register("older", Observe(Later, "Older", null));

        PullRequestPayload retained = (await service.GetAsync(first.Id, Token))!.Detail!.PullRequest!;
        Assert.Equal("Latest", retained.Title);
        Assert.Equal(newer.ToUniversalTime(), retained.ObservedAtUtc);
        Assert.Equal(forkPayload, retained.SourceRepository);
        Assert.Equal("Latest", (await service.GetAsync(latest.Id, Token))!.Detail!.PullRequest!.Title);
        await using EpicDbContext db = Context(directory);
        Assert.Equal(1, await CountAsync(db, "PullRequests"));

        ValueTask<Epic.Reviews.Contracts.Findings.FindingResponse> Register(string operation, PullRequest observation) =>
            service.RegisterAsync(Request with { OperationKey = operation, PullRequest = PullRequestPayloadMapper.FromDomain(observation) }, Token);

        PullRequest Observe(DateTimeOffset time, string title, PullRequestRepository? source) =>
            new(target, 21, null, source, "refs/heads/topic", null, title, "open", false, null, null, null, null, time);
    }

    [Theory, Trait("Requirement", "finding-pull-request-link")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RegisterAsync_MatchesResolvedHostedIdentityWithoutParsingOpaqueLocator(bool hasIdentity)
    {
        using var directory = new TemporaryDirectory();
        var service = new FindingService(await OpenAsync(directory), ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        var hostedRepository = Guid.NewGuid();
        var repositoryId = hostedRepository.ToString("D");
        var organization = Guid.NewGuid();
        var provider = new ProviderConnection(Guid.NewGuid(), organization, RemoteProvider.GitHub, new Uri("https://api.github.com"));
        var target = new PullRequestRepository("github", "acme", "native-billing");
        var repository = new GitRepository(hostedRepository, organization);
        RepositoryRemote remote = repository.LinkHostedRemote(new Uri("https://github.com/acme/billing.git"), provider, "acme/billing", new(target.Provider, target.Organization, target.NativeRepositoryId));
        HostedRepositoryTarget hosted = remote.HostedTarget!;
        await using EpicDbContext db = Context(directory);
        db.InsertRepository(repositoryId, organization.ToString("D"), "GitHub");
        db.InsertProvider(provider.Id.ToString("D"), organization.ToString("D"), provider.Provider.ToString(), provider.ServiceUrl.AbsoluteUri);
        db.InsertRemote(repositoryId, 0, organization.ToString("D"), remote.CloneUrl.AbsoluteUri,
            hosted.ConnectionId.ToString("D"), hosted.RepositoryLocator, hasIdentity ? JsonSerializer.Serialize(hosted.Identity) : null);

        await Assert.ThrowsAsync<ReviewValidationException>(() => Register(new("ado", target.Organization, target.NativeRepositoryId)));
        await Assert.ThrowsAsync<ReviewValidationException>(() => Register(new(target.Provider, "other", target.NativeRepositoryId)));
        await Assert.ThrowsAsync<ReviewValidationException>(() => Register(new(target.Provider, target.Organization, "other")));
        Assert.Equal(0, await CountAsync(db, "PullRequests"));
        if (hasIdentity)
        {
            Reviews.Contracts.Findings.FindingResponse finding = await Register(target);
            Assert.Equal(PullRequestPayloadMapper.FromDomain(Observe(target)), (await service.GetAsync(finding.Id, Token))!.Detail!.PullRequest);
        }
        else
        {
            await Assert.ThrowsAsync<ReviewValidationException>(() => Register(target));
        }

        Task<Epic.Reviews.Contracts.Findings.FindingResponse> Register(PullRequestRepository identity) =>
            service.RegisterAsync(Request with { RepositoryId = hostedRepository, PullRequest = PullRequestPayloadMapper.FromDomain(Observe(identity)) }, Token).AsTask();

        PullRequest Observe(PullRequestRepository identity) =>
            new(identity, 42, null, null, null, null, "Change", "open", false, null, null, null, null, Later);
    }

    [Fact, Trait("Requirement", "finding-repository-scope")]
    public async Task RegisterAsync_ResolvesExplicitRepositoryAcrossCollidingShortNames()
    {
        using var directory = new TemporaryDirectory();
        var service = new FindingService(await OpenAsync(directory), ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        await using EpicDbContext db = Context(directory);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        db.InsertRepository(first.ToString("D"), Guid.NewGuid().ToString("D"), "Unknown", "repo");
        db.InsertRepository(second.ToString("D"), Guid.NewGuid().ToString("D"), "Unknown", "repo");

        await Assert.ThrowsAsync<ReviewValidationException>(() => service.RegisterAsync(Request with { RepositoryId = Guid.Empty }, Token).AsTask());
        Reviews.Contracts.Findings.FindingResponse left = await service.RegisterAsync(Request with { RepositoryId = first }, Token);
        Reviews.Contracts.Findings.FindingResponse right = await service.RegisterAsync(Request with { OperationKey = "other", RepositoryId = second, ReportBase64 = "" }, Token);
        Assert.Equal(first.ToString("D"), await RepositoryOfAsync(db, left.Id));
        Assert.Equal(second.ToString("D"), await RepositoryOfAsync(db, right.Id));
        Assert.Equal(2, await CountAsync(db, "ContentRevisions"));
    }

    [Fact, Trait("Requirement", "finding-display-identity")]
    public async Task DisplayNumbers_AreUniqueAndReplayKeepsTheSameNumber()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse first = await service.RegisterAsync(Request, Token);
        Reviews.Contracts.Findings.FindingResponse second = await service.RegisterAsync(Request with { OperationKey = "second" }, Token);
        Assert.Equal(first.Id, (await service.GetAsync("FND-0001", Token))!.Id);
        Assert.Equal(second.Id, (await service.GetAsync("FND-0002", Token))!.Id);

        Assert.Equal(first.Id, (await service.RegisterAsync(Request, Token)).Id);
        Assert.Null(await service.GetAsync("FND-0003", Token));
    }

    [Fact, Trait("Requirement", "finding-revision-integrity")]
    public async Task RegisterAsync_ReusedArtifactIdentity_RejectsChangesAndKeepsOriginalBytes()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse committed = await service.RegisterAsync(Request, Token);
        RegisterFindingRequest conflict = Request with { OperationKey = "different", ReportBase64 = "" };

        await Assert.ThrowsAsync<ReviewConflictException>(() => service.RegisterAsync(conflict, Token).AsTask());
        Reviews.Contracts.Findings.FindingResponse? loaded = await service.GetAsync(committed.Id, Token);
        Assert.Equal(new byte[] { 97, 13, 10 }, loaded!.Detail!.CurrentRevision.ReportBytes);
        Assert.Equal(FindingRequestMapper.Admit(Request).Revision.Digest, loaded.Detail.CurrentRevision.Digest);
        Assert.Equal(" exact ", loaded.OperationKey);
        Assert.Single(await service.QueryAsync(null, Token));
    }

    [Fact, Trait("Requirement", "finding-evidence-roundtrip")]
    public async Task GetAsync_PreservesOrderedEvidenceAndAbsentVersusEmpty()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        RegisterFindingRequest request = Request with
        {
            ReportBase64 = "",
            BlockMetadata = "",
            OptionalEvidence = new(new("Reporter", "", "subject"), CodeExcerpts: [],
                ReproductionReport: new("Plan", [new("Blocked", Output: "")]),
                Citations: [new("First", Captures: [new("B"), new("A")]), new("Second", Captures: [])])
        };
        Reviews.Contracts.Findings.FindingResponse registered = await service.RegisterAsync(request, Token);

        FindingRevisionResponse revision = (await service.GetAsync(registered.Id, Token))!.Detail!.CurrentRevision;
        Assert.Empty(revision.ReportBytes);
        Assert.Equal("", revision.BlockMetadata);
        Assert.Equal(FindingRequestMapper.Admit(request).Revision.Digest, revision.Digest);
        Assert.Equal("", revision.OptionalEvidence.Reporter!.Initials);
        Assert.Empty(revision.OptionalEvidence.CodeExcerpts!);
        Assert.Null(revision.OptionalEvidence.ReproductionReport!.Verification);
        Assert.Equal("Blocked", Assert.Single(revision.OptionalEvidence.ReproductionReport.ExecutionRuns!).Outcome);
        CitationPayload[] citations = revision.OptionalEvidence.Citations!;
        Assert.Equal(new[] { "First", "Second" }, citations.Select(x => x.Reference));
        Assert.Equal(new[] { "B", "A" }, citations[0].Captures!.Select(x => x.Passage));
        Assert.Empty(citations[1].Captures!);
    }

    [Fact, Trait("Requirement", "finding-revision-transition")]
    public async Task ReviseAsync_KeepsInitialEvidenceAndDoesNotRewriteAnExactReplay()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse registered = await service.RegisterAsync(Request, Token);
        ConcernContentRevision next = FindingRequestMapper.Admit((Request with { RevisionId = "r2", Title = "Next", ReportBase64 = "" })).Revision;

        Assert.True(await repository.ReviseAsync(new(registered.Id), next, Later, Token));
        Assert.False(await repository.ReviseAsync(new(registered.Id), next, Later.AddMinutes(1), Token));

        Reviews.Contracts.Findings.FindingResponse result = (await service.GetAsync(registered.Id, Token))!;
        Assert.Equal("r1", result.Detail!.InitialRevision.RevisionId);
        Assert.Equal(new byte[] { 97, 13, 10 }, result.Detail.InitialRevision.ReportBytes);
        Assert.Equal("r2", result.Detail.CurrentRevision.RevisionId);
        Assert.True(Later.ToUniversalTime().EqualsExact(result.Detail.UpdatedAt));
        Assert.Empty(await service.QueryAsync("First", Token));
        Assert.Equal(registered.Id, Assert.Single(await service.QueryAsync("next", Token)).Id);
        Assert.Equal(registered, await service.RegisterAsync(Request, Token));
    }

    [Fact, Trait("Requirement", "finding-revision-transition")]
    public async Task SaveChangesAsync_StaleVersionRejectsSecondWriter()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse finding = await service.RegisterAsync(Request, Token);
        ConcernContentRevision winning = FindingRequestMapper.Admit(Request with { RevisionId = "r2", Title = "Winning" }).Revision;
        ConcernContentRevision losing = FindingRequestMapper.Admit(Request with { RevisionId = "r3", Title = "Losing" }).Revision;
        var race = new AfterFirstFindingRead(token => repository.ReviseAsync(new(finding.Id), winning, Later, token));
        SqliteFindingStorageService stale = ReviewAdapters.Findings(new ContextFactory(directory, race));

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            stale.ReviseAsync(new(finding.Id), losing, Later.AddMinutes(1), Token));

        Assert.IsType<DbUpdateConcurrencyException>(error.InnerException);
        Reviews.Contracts.Findings.FindingResponse retained = (await service.GetAsync(finding.Id, Token))!;
        Assert.Equal("r2", retained.Detail!.CurrentRevision.RevisionId);
        Assert.True(Later.ToUniversalTime().EqualsExact(retained.Detail.UpdatedAt));
        await using EpicDbContext db = Context(directory);
        Assert.Equal(1L, await db.Database.SqlQuery<long>($"SELECT Version AS Value FROM Findings WHERE FindingId = {finding.Id}").SingleAsync(Token));
    }

    [Fact, Trait("Requirement", "finding-revision-transition")]
    public async Task ReviseAsync_SecondWriterAddsTheSameRevision_IsRejectedAsConflict()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse finding = await service.RegisterAsync(Request, Token);
        ConcernContentRevision next = FindingRequestMapper.Admit(Request with { RevisionId = "r2", Title = "Next" }).Revision;
        // Both writers look the new revision up before either saves, so both try to insert it.
        var race = new AfterRevisionLookup(token => repository.ReviseAsync(new(finding.Id), next, Later, token));
        SqliteFindingStorageService stale = ReviewAdapters.Findings(new ContextFactory(directory, race));

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            stale.ReviseAsync(new(finding.Id), next, Later.AddMinutes(1), Token));

        Assert.IsType<DbUpdateException>(error.InnerException);
        Reviews.Contracts.Findings.FindingResponse retained = (await service.GetAsync(finding.Id, Token))!;
        Assert.Equal("r2", retained.Detail!.CurrentRevision.RevisionId);
        Assert.True(Later.ToUniversalTime().EqualsExact(retained.Detail.UpdatedAt));
        await using EpicDbContext db = Context(directory);
        Assert.Equal(1L, await db.Database.SqlQuery<long>($"SELECT Version AS Value FROM Findings WHERE FindingId = {finding.Id}").SingleAsync(Token));
    }

    [Fact, Trait("Requirement", "finding-storage-constraints")]
    public async Task SaveChangesAsync_ForeignKeysRejectCrossRepositoryPointers()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse finding = await service.RegisterAsync(Request, Token);
        var foreignRepository = Guid.NewGuid();
        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(directory.Path, "reviews.db"), foreignRepository, Token);
        await service.RegisterAsync(Request with
        {
            OperationKey = "foreign-repository-operation",
            RepositoryId = foreignRepository,
            RevisionId = "foreign-revision"
        }, Token);
        await using EpicDbContext db = Context(directory);
        await db.Database.OpenConnectionAsync(Token);
        using DbCommand command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA foreign_keys";
        Assert.Equal(1L, await command.ExecuteScalarAsync(Token));


        // The other repository holds a revision with this identity; the pointer may only name a revision of its own repository.
        SqliteException error = await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE Findings SET CurrentRevisionId = 'foreign-revision' WHERE FindingId = {finding.Id}", Token));
        Assert.Equal(787, error.SqliteExtendedErrorCode);
    }

    [Fact, Trait("Requirement", "finding-detail-integrity")]
    public async Task GetAsync_RoundTripsAcceptedDomainFindingAndRejectsCorruptEvidence()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        ConcernContentRevision initial = FindingRequestMapper.Admit(Request).Revision;
        ConcernContentRevision current = FindingRequestMapper.Admit((Request with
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
        })).Revision;
        var flag = Flag.Raise(new("flag"), new("accepted-owner"), initial, Later.AddHours(-1), "raiser", ReviewTestData.Source);
        DomainFinding finding = flag.Accept(new("accepted-finding"), new("accept"), "decider", Later).InitialFinding
            .Revise(current, Later.AddMinutes(1));
        finding = finding
            .AddNote(new("second"), "First note body", Later.AddMinutes(2))
            .AddNote(new("first"), "Second note body", Later.AddMinutes(3), new(new("repo"), "commit", "src/example.cs"));

        await using EpicDbContext db = Context(directory);
        await StageFlagAsync(db, flag.Accept(new("accepted-finding"), new("accept"), "decider", Later).Flag,
            FixtureIds.Repository.ToString("D"), finding);
        await db.SaveChangesAsync(Token);

        Reviews.Contracts.Findings.FindingResponse loaded = (await ReviewAdapters.FindingService(new ContextFactory(directory)).GetAsync(finding.Id.Value, Token))!;
        FindingDetail detail = loaded.Detail!;
        Assert.Null(loaded.OperationKey);
        Assert.Equal(finding.Owner.Value, detail.OwnerReference);
        Assert.Equal("accepted_flag", detail.Origin);
        Assert.Equal(flag.Id.Value, detail.SourceFlagId);
        Assert.True(finding.CreatedAt.ToUniversalTime().EqualsExact(loaded.RegisteredAt));
        Assert.True(finding.UpdatedAt.ToUniversalTime().EqualsExact(detail.UpdatedAt));
        Assert.Equal(new[] { "second", "first" }, detail.Notes.Select(note => note.Id));
        Assert.Equal("First note body", detail.Notes[0].Body);
        Assert.Null(detail.Notes[0].Placement);
        Assert.Equal("src/example.cs", detail.Notes[1].Placement!.Path);
        Assert.True(Later.AddMinutes(3).ToUniversalTime().EqualsExact(detail.Notes[1].CreatedAt));
        Assert.True(Later.AddMinutes(3).ToUniversalTime().EqualsExact(detail.Notes[1].UpdatedAt));
        Assert.Equal(initial.Reference.RevisionId.Value, detail.InitialRevision.RevisionId);
        Assert.Equal(initial.Digest, detail.InitialRevision.Digest);
        Assert.Equal(current.Reference.RevisionId.Value, detail.CurrentRevision.RevisionId);
        Assert.Equal(current.Digest, detail.CurrentRevision.Digest);
        Assert.Equal(current.SchemaVersion, detail.CurrentRevision.EvidenceSchemaVersion);
        EvidencePayload evidence = detail.CurrentRevision.OptionalEvidence;
        Assert.Equal("excerpt-1", Assert.Single(evidence.CodeExcerpts!).Id);
        Assert.Equal(new[] { new ChainOfEventsStepPayload("first", "excerpt-1"), new("then second") }, evidence.ChainOfEvents);
        Assert.Equal(current.Content, EvidencePayloadMapper.ToContent(evidence, detail.CurrentRevision.Title,
            detail.CurrentRevision.ShortDescription, detail.CurrentRevision.Severity));
        Assert.True(Later.EqualsExact(Assert.Single(evidence.ReproductionReport!.Verification!).RecordedAt!.Value));

        await db.Database.ExecuteSqlRawAsync("UPDATE ContentRevisions SET ReportBytes = X'620D0A' WHERE RevisionId = 'r2'", Token);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => ReviewAdapters.FindingService(new ContextFactory(directory)).GetAsync(finding.Id.Value, Token).AsTask());
        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    [Fact, Trait("Requirement", "finding-write-recovery")]
    public async Task RegisterAsync_CancelledOrBusyWriterLeavesNoPartialRows()
    {
        using var directory = new TemporaryDirectory();
        // Keep the real writer lock without waiting out the production timeout.
        SqliteFindingStorageService repository = await OpenAsync(directory, reviewsTimeout: 1);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.RegisterAsync(Request, new CancellationToken(true)).AsTask());

        await using EpicDbContext db = Context(directory);
        await db.Database.OpenConnectionAsync(Token);
        using SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => service.RegisterAsync(Request, Token).AsTask());
        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        transaction.Rollback();

        Assert.Empty(await service.QueryAsync(null, Token));
        Assert.Equal(0, await CountAsync(db, "ContentRevisions"));
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM FindingRegistrationReceipts").SingleAsync(Token));
    }

    [Fact, Trait("Requirement", "finding-write-recovery")]
    public async Task RegisterAsync_CommitFailureReportsUncertainOutcomeAndAllowsReplay()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        await using EpicDbContext db = Context(directory);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE commit_probe (revision_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
            CREATE TRIGGER fail_commit AFTER INSERT ON FindingRegistrationReceipts
            BEGIN
                INSERT INTO commit_probe VALUES ('absent');
            END;
            """, Token);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => service.RegisterAsync(Request, Token).AsTask());
        Assert.Equal(ReviewStorageFailure.OutcomeUnknown, error.Failure);
        Assert.Empty(await service.QueryAsync(null, Token));
        Assert.Equal(0, await CountAsync(db, "ContentRevisions"));
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM FindingRegistrationReceipts").SingleAsync(Token));
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_commit", Token);

        Reviews.Contracts.Findings.FindingResponse registered = await service.RegisterAsync(Request, Token);
        Assert.Equal(registered, await service.RegisterAsync(Request, Token));
    }

    [Theory, Trait("Requirement", "finding-query-unicode")]
    [InlineData("Éclair", "éCLAIR", true)]
    [InlineData("ΔΟΚΙΜΗ", "δοκιμη", true)]
    [InlineData("БАГ", "баг", true)]
    [InlineData("\U00010400", "\U00010428", true)]
    [InlineData("Éclair", "eclair", false)]
    [InlineData("100%_done", "%_", true)]
    [InlineData("ordinary", "%", false)]
    public async Task QueryAsync_UsesOrdinalUnicodeCaseFoldingForTitleAndDescription(string value, string term, bool matches)
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse title = await service.RegisterAsync(Request with { OperationKey = "title", Title = value }, Token);
        Reviews.Contracts.Findings.FindingResponse description = await service.RegisterAsync(Request with
        {
            OperationKey = "description",
            RevisionId = "description",
            Title = "Other",
            ShortDescription = value
        }, Token);
        IReadOnlyList<Reviews.Contracts.Findings.FindingResponse> results = await service.QueryAsync(" " + term + " ", Token);
        Assert.Equal(matches ? new[] { title.Id, description.Id }.Order(StringComparer.Ordinal) : [],
            results.Select(result => result.Id).Order(StringComparer.Ordinal));
    }

    [Fact, Trait("Requirement", "finding-query-bound")]
    public async Task QueryAsync_CapsResultsAndOrdersByInstantThenIdentity()
    {
        using var directory = new TemporaryDirectory();
        SqliteFindingStorageService repository = await OpenAsync(directory);
        Reviews.Contracts.Findings.FindingResponse finding = await new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(directory)), TimeProvider.System).RegisterAsync(Request, Token);
        await using EpicDbContext db = Context(directory);
        string repositoryId = await RepositoryOfAsync(db, finding.Id);
        for (var index = 0; index < 102; index++)
        {
            await ReviewTestData.RetainFindingAsync(repository, DomainFinding.CreateDirect(new($"test-{index:D3}"),
                new("owner"), FindingRequestMapper.Admit(Request).Revision, Later), Guid.Parse(repositoryId), $"listing-{index}", Token);
        }
        await db.SaveChangesAsync(Token);

        IReadOnlyList<Reviews.Contracts.Findings.FindingResponse> matches = await ReviewAdapters.FindingService(new ContextFactory(directory)).QueryAsync(" first ", Token);
        Assert.Equal(100, matches.Count);
        Assert.Equal(Enumerable.Range(0, 100).Select(i => $"test-{i:D3}"), matches.Select(x => x.Id));
        Assert.All(matches, match => Assert.True(Later.ToUniversalTime().EqualsExact(match.RegisteredAt)));
        Assert.DoesNotContain(matches, match => match.Id == finding.Id);
    }

    [Theory, Trait("Requirement", "database-schema-lineage")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializeAsync_UnrecognizedSchemaFailsWithRecoveryPathAndLeavesDataIntact(bool withHistory)
    {
        using var directory = new TemporaryDirectory();
        await using EpicDbContext db = Context(directory);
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

        SqliteSchemaException error = await Assert.ThrowsAsync<SqliteSchemaException>(() =>
            EpicDatabaseMigrator.ApplyAsync(db.Database.GetDbConnection().DataSource, Token).AsTask());

        Assert.Contains("Unsupported Epic database schema", error.Message);
        Assert.Equal("original", await db.Database.SqlQueryRaw<string>("SELECT operation_key AS Value FROM findings").SingleAsync(Token));
        Assert.Empty(await db.Database.SqlQueryRaw<string>(
            "SELECT name AS Value FROM sqlite_schema WHERE name IN ('__EFMigrationsLock', 'Workspaces', 'Indexes')").ToListAsync(Token));
    }

    [Fact, Trait("Requirement", "flag-decision-provenance")]
    public async Task DbContext_RoundTripsDomainDismissalWithItsOperationReasonAndOffsets()
    {
        using var directory = new TemporaryDirectory();
        await OpenAsync(directory);
        DateTimeOffset raisedAt = Later.AddHours(-1);
        var raised = Flag.Raise(new("dismissed"), new("owner"), FindingRequestMapper.Admit(Request).Revision, raisedAt, "raiser", ReviewTestData.Source);
        Flag dismissed = raised.Dismiss(new("dismiss-operation"), "reviewer", Later, "Retained reason");
        var factory = new ContextFactory(directory);
        await ReviewTestData.RetainFlagAsync(ReviewAdapters.FlagStorage(factory), raised, FixtureIds.Repository, Token);
        await ReviewTestData.RetainDecisionAsync(ReviewAdapters.Decisions(factory), CatalogSeed.Workspace, dismissed, null, Token);

        Flag retained = await ReviewTestData.LoadFlagAsync(ReviewAdapters.Decisions(factory), CatalogSeed.Workspace, dismissed.Id, Token);
        Assert.Equal(FlagState.Dismissed, retained.State);
        Assert.True(raisedAt.ToUniversalTime().EqualsExact(retained.RaisedAt));
        Assert.Equal(raised.Source, retained.Source);
        Assert.Equal(dismissed.Decision, retained.Decision);
        Assert.Equal("dismiss-operation", retained.Decision!.OperationKey.Value);
        Assert.Equal("Retained reason", retained.Decision.Reason);
        Assert.True(Later.ToUniversalTime().EqualsExact(retained.Decision.DecidedAt));
        Assert.True(dismissed.DraftContentRevision.HasSameContent(retained.DraftContentRevision));
    }

    [Fact, Trait("Requirement", "labs-workspace-findings")]
    public async Task WorkspaceReviewCatalog_ReadsOneSnapshotWhenAFlagIsAcceptedBetweenQueries()
    {
        using var directory = new TemporaryDirectory();
        await OpenAsync(directory);
        var repositoryId = Guid.NewGuid().ToString("D");
        var workspaceId = Guid.NewGuid();
        var organizationId = Guid.NewGuid().ToString("D");
        ConcernContentRevision original = FindingRequestMapper.Admit(Request).Revision;
        var legacySeverity = Severity.FromRetained("major");
        var revision = new ConcernContentRevision(original.Reference, original.SchemaVersion,
            new(original.Content.Title, original.Content.ShortDescription, legacySeverity), original.GetReportBytes());
        var flag = Flag.Raise(new("concurrent-flag"), new("owner"), revision, Later.AddHours(-1), "raiser", ReviewTestData.Source);
        await using (EpicDbContext db = Context(directory))
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode = WAL", Token);
            db.InsertWorkspace(workspaceId.ToString("D"), organizationId, "workspace", "Workspace");
            db.InsertRepository(repositoryId, organizationId, "Local");
            db.InsertCheckout(repositoryId, workspaceId.ToString("D"), organizationId, "Repo", "REPO", null);
        }

        // Registration admits only current severities, so the historical label is retained through the storage port.
        await ReviewTestData.RetainFlagAsync(ReviewAdapters.FlagStorage(new ContextFactory(directory)), flag, Guid.Parse(repositoryId), Token);

        var review = new FlagDecisionService(ReviewAdapters.Decisions(new ContextFactory(directory)), new FixedClock(Later));
        var accept = new AcceptBeforeFlagsQuery(async token => (await review.DecideAsync(new(workspaceId, flag.Id.Value, flag.DraftContentRevisionId.RevisionId.Value, FlagVerdict.Accepted, "decider"), token)).FindingId);
        SqliteReviewQueryService catalog = ReviewAdapters.Query(new ContextFactory(directory, accept));

        ReviewSnapshot before = await catalog.ReadAsync(new(workspaceId), Token);
        Assert.NotNull(accept.FindingId);
        Assert.Empty(before.Findings.Items);
        FlagSummary raised = Assert.Single(before.Flags.Items);
        Assert.Equal(FlagStatus.Raised, raised.Status);
        Assert.Equal(ReviewSeverity.Medium, raised.Revision.Severity);
        Assert.Null(raised.Decision);

        ReviewSnapshot after = await catalog.ReadAsync(new(workspaceId), Token);
        FindingSummary finding = Assert.Single(after.Findings.Items);
        Assert.Equal(accept.FindingId, finding.Id);
        Assert.Equal(ReviewSeverity.Medium, finding.Revision.Severity);
        await using EpicDbContext retained = Context(directory);
        Assert.Equal("major|" + revision.Digest, await retained.Database.SqlQueryRaw<string>(
            "SELECT Severity || '|' || DigestSha256 AS Value FROM ContentRevisions").SingleAsync(Token));
        Assert.Equal(accept.FindingId, Assert.Single(after.Flags.Items).Decision!.FindingId);
        Assert.Equal(FlagStatus.Accepted, Assert.Single(after.Flags.Items).Status);
    }

    private static async Task StageFlagAsync(EpicDbContext db, Flag flag, string repositoryId, DomainFinding? finding = null)
    {
        string databasePath = db.Database.GetDbConnection().DataSource;
        var raised = Flag.Raise(flag.Id, flag.Owner, flag.DraftContentRevision, flag.RaisedAt, flag.RaisedBy, flag.Source!);
        await ReviewTestData.RetainFlagAsync(new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(databasePath)), raised, Guid.Parse(repositoryId), Token);
        if (flag.Decision is not null)
        {
            string workspaceId = await db.Database.SqlQuery<string>(
                $"SELECT WorkspaceId AS Value FROM WorkspaceRepositories WHERE RepositoryId = {repositoryId}").FirstAsync(Token);
            var catalog = new Epic.Workspace.Data.Sql.SqliteWorkspaceCatalogQueryService(databasePath);
            await ReviewTestData.RetainDecisionAsync(new SqliteFlagDecisionStorageService(ReviewAdapters.UnitOfWork(databasePath), catalog),
                Guid.Parse(workspaceId), flag, finding, Token);
        }
    }

    private static async Task<SqliteFindingStorageService> OpenAsync(TemporaryDirectory directory, int? reviewsTimeout = null)
    {
        SqliteFindingStorageService repository = ReviewAdapters.Findings(new ContextFactory(directory, reviewsTimeout: reviewsTimeout));
        await EpicDatabaseMigrator.ApplyAsync(Path.Combine(directory.Path, "reviews.db"), Token);
        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(directory.Path, "reviews.db"), FixtureIds.Repository, Token);
        return repository;
    }

    private static Task<int> CountAsync(EpicDbContext db, string table) =>
        db.Database.SqlQueryRaw<int>(table switch
        {
            "Findings" => "SELECT count(*) AS Value FROM Findings",
            "FindingNotes" => "SELECT count(*) AS Value FROM FindingNotes",
            "ContentRevisions" => "SELECT count(*) AS Value FROM ContentRevisions",
            "FindingRegistrationReceipts" => "SELECT count(*) AS Value FROM FindingRegistrationReceipts",
            "PullRequests" => "SELECT count(*) AS Value FROM PullRequests",
            _ => throw new ArgumentOutOfRangeException(nameof(table))
        }).SingleAsync(Token);

    private static Task<string> RepositoryOfAsync(EpicDbContext db, string findingId) =>
        db.Database.SqlQuery<string>($"SELECT RepositoryId AS Value FROM Findings WHERE FindingId = {findingId}").SingleAsync(Token);

    private static EpicDbContext Context(TemporaryDirectory directory) => new ContextFactory(directory).CreateDbContext();

    private sealed class ContextFactory(TemporaryDirectory directory, DbCommandInterceptor? interceptor = null, int? reviewsTimeout = null) : IDbContextFactory<EpicDbContext>, IDbContextFactory<ReviewsDbContext>
    {
        ReviewsDbContext IDbContextFactory<ReviewsDbContext>.CreateDbContext()
        {
            string connection = EpicDatabase.ConnectionString(Path.Combine(directory.Path, "reviews.db"));
            if (reviewsTimeout is int timeout)
            {
                connection = new SqliteConnectionStringBuilder(connection) { DefaultTimeout = timeout }.ToString();
            }

            DbContextOptionsBuilder<ReviewsDbContext> options = new DbContextOptionsBuilder<ReviewsDbContext>().UseSqlite(connection);
            if (interceptor is not null)
            {
                options.AddInterceptors(interceptor);
            }

            return new(options.Options);
        }

        public EpicDbContext CreateDbContext()
        {
            var connection = new SqliteConnectionStringBuilder(EpicDatabase.ConnectionString(
                Path.Combine(directory.Path, "reviews.db")))
            { DefaultTimeout = 1 };
            DbContextOptionsBuilder<EpicDbContext> options = new DbContextOptionsBuilder<EpicDbContext>().UseSqlite(connection.ToString());
            if (interceptor is not null)
            {
                options.AddInterceptors(interceptor);
            }

            return new(options.Options);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class AfterFirstFindingRead(Func<CancellationToken, Task> compete) : DbCommandInterceptor
    {
        private bool _read;
        private bool _competed;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            // The Finding row is in memory and its reader is closed; the competing writer commits before this writer saves.
            if (_read && !_competed)
            {
                _competed = true;
                await compete(cancellationToken);
            }

            _read |= command.CommandText.Contains("FROM \"Findings\"", StringComparison.Ordinal);
            return result;
        }
    }

    private sealed class AfterRevisionLookup(Func<CancellationToken, Task> compete) : DbCommandInterceptor
    {
        private bool _competed;

        public override async ValueTask<InterceptionResult> DataReaderClosingAsync(DbCommand command, DataReaderClosingEventData eventData,
            InterceptionResult result)
        {
            // This writer has looked the new revision up and did not find it; the competing writer commits before this writer saves.
            if (!_competed && command.CommandText.Contains("FROM \"ContentRevisions\"", StringComparison.Ordinal))
            {
                _competed = true;
                await compete(CancellationToken.None);
            }

            return result;
        }
    }

    private sealed class AcceptBeforeFlagsQuery(Func<CancellationToken, Task<string?>> accept) : DbCommandInterceptor
    {
        private int _flagQueries;
        internal string? FindingId { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            // A concurrent acceptance between the two pages must not split their committed state.
            if (command.CommandText.Contains("FROM \"Flags\" AS", StringComparison.Ordinal) && ++_flagQueries == 1)
            {
                FindingId = await accept(cancellationToken);
            }

            return result;
        }
    }
}
