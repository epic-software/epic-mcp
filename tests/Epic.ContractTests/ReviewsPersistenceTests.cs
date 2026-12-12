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
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ModelContextProtocol;
using DomainFinding = Epic.Reviews.Domain.Finding;
using FindingDetail = Epic.Reviews.Contracts.Findings.FindingDetailResponse;
using Severity = Epic.Reviews.Domain.Severity;

namespace Epic.ContractTests;

/// <summary>
/// Pins <see cref="DomainFinding"/> and <see cref="Flag"/> persistence against migrated temporary SQLite databases and fixture adapters.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ReviewsPersistenceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private Task<SqliteFindingStorageService> Sut => OpenAsync(_directory);

    private static readonly CancellationToken Token = CancellationToken.None;
    private static readonly RegisterFindingRequest Request = new(" exact ", "First", "Description", "owner",
        "repo", "r1", 1, "High", "YQ0K", FixtureIds.Repository);
    private static readonly DateTimeOffset Later = new(2099, 1, 1, 9, 30, 0, TimeSpan.FromHours(5.5));

    public void Dispose() => _directory.Dispose();

    [Test, Property("Requirement", "finding-generated-schema")]
    public async Task GenerateDatabase_MatchesTheFindingModelAndLeavesTheTablesEmpty()
    {
        // Arrange
        await using EpicDbContext db = Context(_directory);

        // Act
        var actual = db.Database.HasPendingModelChanges();

        // Assert
        await Assert.That(actual).IsFalse();
        // The model maps persistence rows. The immutable aggregates are rebuilt from them and are never tracked.
        string[] mapped = db.Model.GetEntityTypes().Select(entity => entity.ClrType.FullName!).ToArray();
        await Assert.That(mapped).Contains("Epic.Reviews.Data.Sql.Rows.FindingRow");
        await Assert.That(mapped).Contains("Epic.Reviews.Data.Sql.Rows.FlagRow");
        await Assert.That(mapped).Contains("Epic.Reviews.Data.Sql.Rows.FlagDecisionRow");
        await Assert.That(mapped).DoesNotContain(name => name.StartsWith("Epic.Reviews.Domain.", StringComparison.Ordinal));

        await EpicDatabaseMigrator.ApplyAsync(db.Database.GetDbConnection().DataSource, Token);

        await Assert.That(await db.Database.GetAppliedMigrationsAsync(Token)).IsEquivalentTo(db.Database.GetMigrations(), CollectionOrdering.Matching);
        await Assert.That(await db.Database.GetPendingMigrationsAsync(Token)).IsEmpty();
        await Assert.That(await CountAsync(db, "Findings")).IsEqualTo(0);
        await Assert.That(await CountAsync(db, "FindingNotes")).IsEqualTo(0);
        await Assert.That(await CountAsync(db, "ContentRevisions")).IsEqualTo(0);
        await Assert.That(await CountAsync(db, "FindingRegistrationReceipts")).IsEqualTo(0);
    }


    [Test, Property("Requirement", "finding-pull-request-link")]
    public async Task RegisterAsync_PersistsAnExternalPullRequestAndKeepsItsForkAndDraftState()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        var target = new Epic.Reviews.Domain.PullRequests.PullRequestRepository("github", "organization", "native-target");
        var source = new Epic.Reviews.Domain.PullRequests.PullRequestRepository("github", "fork-owner", "native-source");
        var observation = new Epic.Reviews.Domain.PullRequests.PullRequest(target, null, "change/A-21", source,
            "refs/heads/topic", "refs/heads/main", "Changes", "open", true, null, null, null,
            new Uri("https://example.test/review/change-A-21"), Later);
        RegisterFindingRequest request = Request with { PullRequest = PullRequestPayloadMapper.FromDomain(observation) };
        Reviews.Contracts.Findings.FindingResponse registered = await service.RegisterAsync(request, Token);

        // Act
        PullRequestPayload loaded = (await service.GetAsync(registered.Id, Token))!.Detail!.PullRequest!;

        // Assert
        await Assert.That(loaded.Reference).IsEqualTo("external:change/A-21");
        await Assert.That(loaded.TargetRepository).IsEqualTo(new PullRequestRepositoryPayload("github", "organization", "native-target"));
        await Assert.That(loaded.SourceRepository).IsEqualTo(new PullRequestRepositoryPayload("github", "fork-owner", "native-source"));
        await Assert.That(loaded.TargetRefName).IsEqualTo("refs/heads/main");
        await Assert.That(loaded.Status).IsEqualTo("open");
        await Assert.That(loaded.IsDraft).IsTrue();
        await Assert.That(loaded.CreatedBy).IsNull();
        await Assert.That(loaded.ObservedAtUtc).IsEqualTo(Later.ToUniversalTime());
        await Assert.That(loaded.WebUrl).IsEqualTo(observation.WebUrl);
        await Assert.That((await service.RegisterAsync(request, Token)).Id).IsEqualTo(registered.Id);
        await Assert.That(() => service.RegisterAsync(Request, Token).AsTask()).ThrowsExactly<ReviewConflictException>();
    }

    [Test, Property("Requirement", "finding-pull-request-link")]
    public async Task RegisterAsync_UpdatesSharedPullRequestFromNewerObservationsAndEnrichesEqualObservations()
    {
        // Arrange
        var service = new FindingService(await Sut, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        var target = new PullRequestRepository("github", "organization", "native-target");
        var fork = new PullRequestRepository("github", "fork-owner", "native-source");
        var forkPayload = new PullRequestRepositoryPayload("github", "fork-owner", "native-source");

        Reviews.Contracts.Findings.FindingResponse first = await Register("first", Observe(Later, "Initial", null));
        await Register("equal", Observe(Later, "Same time", fork));

        // Act
        PullRequestPayload enriched = (await service.GetAsync(first.Id, Token))!.Detail!.PullRequest!;

        // Assert
        await Assert.That(enriched.Title).IsEqualTo("Initial");
        await Assert.That(enriched.SourceRepository).IsEqualTo(forkPayload);

        DateTimeOffset newer = Later.AddHours(1);
        Reviews.Contracts.Findings.FindingResponse latest = await Register("newer", Observe(newer, "Latest", fork));
        await Register("older", Observe(Later, "Older", null));

        PullRequestPayload retained = (await service.GetAsync(first.Id, Token))!.Detail!.PullRequest!;
        await Assert.That(retained.Title).IsEqualTo("Latest");
        await Assert.That(retained.ObservedAtUtc).IsEqualTo(newer.ToUniversalTime());
        await Assert.That(retained.SourceRepository).IsEqualTo(forkPayload);
        await Assert.That((await service.GetAsync(latest.Id, Token))!.Detail!.PullRequest!.Title).IsEqualTo("Latest");
        await using EpicDbContext db = Context(_directory);
        await Assert.That(await CountAsync(db, "PullRequests")).IsEqualTo(1);

        ValueTask<Epic.Reviews.Contracts.Findings.FindingResponse> Register(string operation, PullRequest observation) =>
            service.RegisterAsync(Request with { OperationKey = operation, PullRequest = PullRequestPayloadMapper.FromDomain(observation) }, Token);

        PullRequest Observe(DateTimeOffset time, string title, PullRequestRepository? source) =>
            new(target, 21, null, source, "refs/heads/topic", null, title, "open", false, null, null, null, null, time);
    }

    [Test, Property("Requirement", "finding-pull-request-link")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RegisterAsync_MatchesResolvedHostedIdentityWithoutParsingOpaqueLocator(bool hasIdentity)
    {
        // Arrange
        var service = new FindingService(await Sut, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        var hostedRepository = Guid.NewGuid();
        var repositoryId = hostedRepository.ToString("D");
        var organization = Guid.NewGuid();
        var provider = new ProviderConnection(Guid.NewGuid(), organization, RemoteProvider.GitHub, new Uri("https://api.github.com"));
        var target = new PullRequestRepository("github", "acme", "native-billing");
        var repository = new GitRepository(hostedRepository, organization);
        RepositoryRemote remote = repository.LinkHostedRemote(new Uri("https://github.com/acme/billing.git"), provider, "acme/billing", new(target.Provider, target.Organization, target.NativeRepositoryId));
        HostedRepositoryTarget hosted = remote.HostedTarget!;
        await using EpicDbContext db = Context(_directory);
        db.InsertReleasedRepository(repositoryId, organization.ToString("D"), "GitHub");
        db.InsertProvider(provider.Id.ToString("D"), organization.ToString("D"), provider.Provider.ToString(), provider.ServiceUrl.AbsoluteUri);
        db.InsertRemote(repositoryId, 0, organization.ToString("D"), remote.CloneUrl.AbsoluteUri,
            hosted.ConnectionId.ToString("D"), hosted.RepositoryLocator, hasIdentity ? JsonSerializer.Serialize(hosted.Identity) : null);

        // Act
        Func<Task> act = () => Register(new("ado", target.Organization, target.NativeRepositoryId));

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewValidationException>();
        await Assert.That(() => Register(new(target.Provider, "other", target.NativeRepositoryId))).ThrowsExactly<ReviewValidationException>();
        await Assert.That(() => Register(new(target.Provider, target.Organization, "other"))).ThrowsExactly<ReviewValidationException>();
        await Assert.That(await CountAsync(db, "PullRequests")).IsEqualTo(0);
        if (hasIdentity)
        {
            Reviews.Contracts.Findings.FindingResponse finding = await Register(target);
            await Assert.That((await service.GetAsync(finding.Id, Token))!.Detail!.PullRequest).IsEqualTo(PullRequestPayloadMapper.FromDomain(Observe(target)));
        }
        else
        {
            await Assert.That(() => Register(target)).ThrowsExactly<ReviewValidationException>();
        }

        Task<Epic.Reviews.Contracts.Findings.FindingResponse> Register(PullRequestRepository identity) =>
            service.RegisterAsync(Request with { RepositoryId = hostedRepository, PullRequest = PullRequestPayloadMapper.FromDomain(Observe(identity)) }, Token).AsTask();

        PullRequest Observe(PullRequestRepository identity) =>
            new(identity, 42, null, null, null, null, "Change", "open", false, null, null, null, null, Later);
    }

    [Test, Property("Requirement", "finding-repository-scope")]
    public async Task RegisterAsync_ResolvesExplicitRepositoryAcrossCollidingShortNames()
    {
        // Arrange
        var service = new FindingService(await Sut, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        await using EpicDbContext db = Context(_directory);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        db.InsertReleasedRepository(first.ToString("D"), Guid.NewGuid().ToString("D"), "Unknown", "repo");
        db.InsertReleasedRepository(second.ToString("D"), Guid.NewGuid().ToString("D"), "Unknown", "repo");

        // Act
        Func<Task> act = () => service.RegisterAsync(Request with { RepositoryId = Guid.Empty }, Token).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewValidationException>();
        Reviews.Contracts.Findings.FindingResponse left = await service.RegisterAsync(Request with { RepositoryId = first }, Token);
        Reviews.Contracts.Findings.FindingResponse right = await service.RegisterAsync(Request with { OperationKey = "other", RepositoryId = second, ReportBase64 = "" }, Token);
        await Assert.That(await RepositoryOfAsync(db, left.Id)).IsEqualTo(first.ToString("D"));
        await Assert.That(await RepositoryOfAsync(db, right.Id)).IsEqualTo(second.ToString("D"));
        await Assert.That(await CountAsync(db, "ContentRevisions")).IsEqualTo(2);
    }

    [Test, Property("Requirement", "finding-display-identity")]
    public async Task DisplayNumbers_AreUniqueAndReplayKeepsTheSameNumber()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse first = await service.RegisterAsync(Request, Token);
        Reviews.Contracts.Findings.FindingResponse second = await service.RegisterAsync(Request with { OperationKey = "second" }, Token);

        // Act
        var actual = (await service.GetAsync("FND-0001", Token))!.Id;

        // Assert
        await Assert.That(actual).IsEqualTo(first.Id);
        await Assert.That((await service.GetAsync("FND-0002", Token))!.Id).IsEqualTo(second.Id);

        await Assert.That((await service.RegisterAsync(Request, Token)).Id).IsEqualTo(first.Id);
        await Assert.That(() => service.GetAsync("FND-0003", Token).AsTask()).ThrowsExactly<ReviewNotFoundException>();
    }

    [Test, Property("Requirement", "finding-revision-integrity")]
    public async Task RegisterAsync_ReusedArtifactIdentity_RejectsChangesAndKeepsOriginalBytes()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse committed = await service.RegisterAsync(Request, Token);
        RegisterFindingRequest conflict = Request with { OperationKey = "different", ReportBase64 = "" };

        // Act
        Func<Task> act = () => service.RegisterAsync(conflict, Token).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewConflictException>();
        Reviews.Contracts.Findings.FindingResponse? loaded = await service.GetAsync(committed.Id, Token);
        await Assert.That(loaded!.Detail!.CurrentRevision.ReportBytes).IsEquivalentTo(new byte[] { 97, 13, 10 }, CollectionOrdering.Matching);
        await Assert.That(loaded.Detail.CurrentRevision.Digest).IsEqualTo(FindingRequestMapper.Admit(Request).Revision.Digest);
        await Assert.That(loaded.OperationKey).IsEqualTo(" exact ");
        await Assert.That(await service.QueryAsync(null, Token)).HasSingleItem();
    }

    [Test, Property("Requirement", "finding-evidence-roundtrip")]
    public async Task GetAsync_PreservesOrderedEvidenceAndAbsentVersusEmpty()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        RegisterFindingRequest request = Request with
        {
            ReportBase64 = "",
            BlockMetadata = "",
            OptionalEvidence = new(new("Reporter", "", "subject"), CodeExcerpts: [],
                ReproductionReport: new("Plan", [new("Blocked", Output: "")]),
                Citations: [new("First", Captures: [new("B"), new("A")]), new("Second", Captures: [])])
        };
        Reviews.Contracts.Findings.FindingResponse registered = await service.RegisterAsync(request, Token);

        // Act
        FindingRevisionResponse revision = (await service.GetAsync(registered.Id, Token))!.Detail!.CurrentRevision;

        // Assert
        await Assert.That(revision.ReportBytes).IsEmpty();
        await Assert.That(revision.BlockMetadata).IsEqualTo("");
        await Assert.That(revision.Digest).IsEqualTo(FindingRequestMapper.Admit(request).Revision.Digest);
        await Assert.That(revision.OptionalEvidence.Reporter!.Initials).IsEqualTo("");
        await Assert.That(revision.OptionalEvidence.CodeExcerpts!).IsEmpty();
        await Assert.That(revision.OptionalEvidence.ReproductionReport!.Verification).IsNull();
        await Assert.That((revision.OptionalEvidence.ReproductionReport.ExecutionRuns!.Single()).Outcome).IsEqualTo("Blocked");
        CitationPayload[] citations = revision.OptionalEvidence.Citations!;
        await Assert.That(citations.Select(x => x.Reference)).IsEquivalentTo(new[] { "First", "Second" }, CollectionOrdering.Matching);
        await Assert.That(citations[0].Captures!.Select(x => x.Passage)).IsEquivalentTo(new[] { "B", "A" }, CollectionOrdering.Matching);
        await Assert.That(citations[1].Captures!).IsEmpty();
    }

    [Test, Property("Requirement", "finding-revision-transition")]
    public async Task ReviseAsync_KeepsInitialEvidenceAndDoesNotRewriteAnExactReplay()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse registered = await service.RegisterAsync(Request, Token);
        ConcernContentRevision next = FindingRequestMapper.Admit((Request with { RevisionId = "r2", Title = "Next", ReportBase64 = "" })).Revision;

        // Act
        var actual = await repository.ReviseAsync(new(registered.Id), next, Later, Token);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(await repository.ReviseAsync(new(registered.Id), next, Later.AddMinutes(1), Token)).IsFalse();

        Reviews.Contracts.Findings.FindingResponse result = (await service.GetAsync(registered.Id, Token))!;
        await Assert.That(result.Detail!.InitialRevision.RevisionId).IsEqualTo("r1");
        await Assert.That(result.Detail.InitialRevision.ReportBytes).IsEquivalentTo(new byte[] { 97, 13, 10 }, CollectionOrdering.Matching);
        await Assert.That(result.Detail.CurrentRevision.RevisionId).IsEqualTo("r2");
        await Assert.That(Later.ToUniversalTime().EqualsExact(result.Detail.UpdatedAt)).IsTrue();
        await Assert.That(await service.QueryAsync("First", Token)).IsEmpty();
        await Assert.That(((await service.QueryAsync("next", Token)).Single()).Id).IsEqualTo(registered.Id);
        await Assert.That(await service.RegisterAsync(Request, Token)).IsEqualTo(registered);
    }

    [Test, Property("Requirement", "finding-revision-transition")]
    public async Task ReviseAsync_LostCommitAcknowledgement_ReopensAndReplaysWithoutWritingAgain()
    {
        SqliteFindingStorageService seed = await Sut;
        var factory = new ContextFactory(_directory);
        var service = new FindingService(seed, ReviewAdapters.Catalog(factory), TimeProvider.System);
        FindingResponse finding = await service.RegisterAsync(Request, Token);
        ConcernContentRevision next = FindingRequestMapper.Admit(Request with { RevisionId = "r2", Title = "Next" }).Revision;
        var acknowledgement = new LostSqliteCommitAcknowledgement();
        SqliteFindingStorageService interrupted = ReviewAdapters.Findings(new ContextFactory(_directory, acknowledgement));
        acknowledgement.Arm();

        Task<bool> revised = interrupted.ReviseAsync(new(finding.Id), next, Later, Token);

        await Assert.That(revised.IsFaulted).IsTrue();
        ReviewStorageException failure = (await Assert.That(() => revised).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(failure.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        await Assert.That(failure.InnerException).IsTypeOf<IOException>();
        var reopened = new ContextFactory(_directory);
        FindingDetail retained = (await ReviewAdapters.FindingService(reopened).GetAsync(finding.Id, Token))!.Detail!;
        await Assert.That(retained.InitialRevision.RevisionId).IsEqualTo("r1");
        await Assert.That(retained.InitialRevision.ReportBytes).IsEquivalentTo(new byte[] { 97, 13, 10 }, CollectionOrdering.Matching);
        await Assert.That(retained.CurrentRevision.RevisionId).IsEqualTo("r2");
        await Assert.That(retained.CurrentRevision.Digest).IsEqualTo(next.Digest);
        await Assert.That(await ReviewAdapters.Findings(reopened).ReviseAsync(new(finding.Id), next, Later.AddMinutes(1), Token)).IsFalse();

        await using EpicDbContext db = reopened.CreateDbContext();
        await Assert.That(await db.Database.SqlQuery<long>($"SELECT Version AS Value FROM Findings WHERE FindingId = {finding.Id}")
            .SingleAsync(Token)).IsEqualTo(1L);
    }

    [Test, Property("Requirement", "finding-revision-transition")]
    public async Task SaveChanges_StaleVersionRejectsSecondWriter()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse finding = await service.RegisterAsync(Request, Token);
        ConcernContentRevision winning = FindingRequestMapper.Admit(Request with { RevisionId = "r2", Title = "Winning" }).Revision;
        ConcernContentRevision losing = FindingRequestMapper.Admit(Request with { RevisionId = "r3", Title = "Losing" }).Revision;
        var race = new AfterFirstFindingRead(() => repository.ReviseAsync(new(finding.Id), winning, Later, Token).GetAwaiter().GetResult());
        SqliteFindingStorageService stale = ReviewAdapters.Findings(new ContextFactory(_directory, race));

        // Act
        Func<Task<bool>> act = () =>
            stale.ReviseAsync(new(finding.Id), losing, Later.AddMinutes(1), Token);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.InnerException).IsTypeOf<DbUpdateConcurrencyException>();
        Reviews.Contracts.Findings.FindingResponse retained = (await service.GetAsync(finding.Id, Token))!;
        await Assert.That(retained.Detail!.CurrentRevision.RevisionId).IsEqualTo("r2");
        await Assert.That(Later.ToUniversalTime().EqualsExact(retained.Detail.UpdatedAt)).IsTrue();
        await using EpicDbContext db = Context(_directory);
        await Assert.That(await db.Database.SqlQuery<long>($"SELECT Version AS Value FROM Findings WHERE FindingId = {finding.Id}").SingleAsync(Token)).IsEqualTo(1L);
    }

    [Test, Property("Requirement", "finding-revision-transition")]
    public async Task ReviseAsync_SecondWriterAddsTheSameRevision_IsRejectedAsConflict()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse finding = await service.RegisterAsync(Request, Token);
        ConcernContentRevision next = FindingRequestMapper.Admit(Request with { RevisionId = "r2", Title = "Next" }).Revision;
        // Both writers look the new revision up before either saves, so both try to insert it.
        var race = new AfterRevisionLookup(() => repository.ReviseAsync(new(finding.Id), next, Later, Token).GetAwaiter().GetResult());
        SqliteFindingStorageService stale = ReviewAdapters.Findings(new ContextFactory(_directory, race));

        // Act
        Func<Task<bool>> act = () =>
            stale.ReviseAsync(new(finding.Id), next, Later.AddMinutes(1), Token);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.InnerException).IsTypeOf<DbUpdateException>();
        Reviews.Contracts.Findings.FindingResponse retained = (await service.GetAsync(finding.Id, Token))!;
        await Assert.That(retained.Detail!.CurrentRevision.RevisionId).IsEqualTo("r2");
        await Assert.That(Later.ToUniversalTime().EqualsExact(retained.Detail.UpdatedAt)).IsTrue();
        await using EpicDbContext db = Context(_directory);
        await Assert.That(await db.Database.SqlQuery<long>($"SELECT Version AS Value FROM Findings WHERE FindingId = {finding.Id}").SingleAsync(Token)).IsEqualTo(1L);
    }

    /// <summary>
    /// Seeds both fixture checkouts when two repository identities share their final four digits.
    /// </summary>
    [Test]
    public async Task EnsureRepositoryAsync_DistinctRepositoryIdsWithTheSameSuffix_SeedsBothCheckouts()
    {
        await Sut;
        string path = Path.Combine(_directory.Path, "reviews.db");
        var other = new Guid("20000000-0000-0000-0000-000000000001");
        var catalog = new SqliteWorkspaceCatalogQueryService(path, WorkspaceAccess.Only(CatalogSeed.Workspace));

        await CatalogSeed.EnsureRepositoryAsync(path, other, cancellationToken: Token);

        IReadOnlyList<RepositoryCheckout> checkouts = catalog.ListRepositories(CatalogSeed.Workspace, cancellationToken: Token);
        await Assert.That(checkouts.Select(checkout => checkout.RepositoryId)).IsEquivalentTo(new[] { CatalogSeed.Repository, other });
    }

    /// <summary>
    /// Rolls back a fixture repository insert when its checkout name already belongs to another repository.
    /// </summary>
    [Test]
    public async Task EnsureRepositoryAsync_CheckoutNameAlreadyExists_RollsBackRepositoryInsert()
    {
        await Sut;
        string path = Path.Combine(_directory.Path, "reviews.db");
        var repository = new Guid("20000000-0000-0000-0000-000000000057");
        var occupiedKey = "FIXTURE 20000000-0000-0000-0000-000000000057";
        await using EpicDbContext db = Context(_directory);
        await db.Database.ExecuteSqlAsync($"UPDATE WorkspaceRepositories SET CheckoutNameKey = {occupiedKey} WHERE RepositoryId = {CatalogSeed.Repository}", Token);

        Func<Task> act = () => CatalogSeed.EnsureRepositoryAsync(path, repository, cancellationToken: Token);

        SqliteException error = (await Assert.That(act).ThrowsExactly<SqliteException>())!;
        await Assert.That(error.SqliteExtendedErrorCode).IsEqualTo(2067);
        long rows = await db.Database.SqlQuery<long>($"SELECT COUNT(*) AS Value FROM Repositories WHERE RepositoryId = {repository}").SingleAsync(Token);
        await Assert.That(rows).IsEqualTo(0L);
    }

    /// <summary>
    /// Rejects a <see cref="DomainFinding"/> pointer to another repository's revision through SQLite's foreign key constraint.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-EVIDENCE")]
    public async Task SaveChangesAsync_ForeignKeysRejectCrossRepositoryPointers()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse finding = await service.RegisterAsync(Request, Token);
        var foreignRepository = new Guid("20000000-0000-0000-0000-000000000002");
        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(_directory.Path, "reviews.db"), foreignRepository, cancellationToken: Token);
        await service.RegisterAsync(Request with
        {
            OperationKey = "foreign-repository-operation",
            RepositoryId = foreignRepository,
            RevisionId = "foreign-revision"
        }, Token);
        await using EpicDbContext db = Context(_directory);
        await db.Database.OpenConnectionAsync(Token);
        using DbCommand command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA foreign_keys";

        await Assert.That(await command.ExecuteScalarAsync(Token)).IsEqualTo(1L);

        // An existing foreign revision isolates the repository part of the composite constraint.
        Func<Task> act = () =>
            db.Database.ExecuteSqlAsync($"UPDATE Findings SET CurrentRevisionId = 'foreign-revision' WHERE FindingId = {finding.Id}", Token);

        SqliteException error = (await Assert.That(act).ThrowsExactly<SqliteException>())!;
        await Assert.That(error.SqliteExtendedErrorCode).IsEqualTo(787);
    }

    [Test, Property("Requirement", "finding-detail-integrity")]
    public async Task GetAsync_RoundTripsAcceptedDomainFindingAndRejectsCorruptEvidence()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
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

        await using EpicDbContext db = Context(_directory);
        await StageFlagAsync(db, flag.Accept(new("accepted-finding"), new("accept"), "decider", Later).Flag,
            FixtureIds.Repository.ToString("D"), finding);
        await db.SaveChangesAsync(Token);

        Reviews.Contracts.Findings.FindingResponse loaded = (await ReviewAdapters.FindingService(new ContextFactory(_directory)).GetAsync(finding.Id.Value, Token))!;

        // Act
        FindingDetail detail = loaded.Detail!;

        // Assert
        await Assert.That(loaded.OperationKey).IsNull();
        await Assert.That(detail.OwnerReference).IsEqualTo(finding.Owner.Value);
        await Assert.That(detail.Origin).IsEqualTo("accepted_flag");
        await Assert.That(detail.SourceFlagId).IsEqualTo(flag.Id.Value);
        await Assert.That(finding.CreatedAt.ToUniversalTime().EqualsExact(loaded.RegisteredAt)).IsTrue();
        await Assert.That(finding.UpdatedAt.ToUniversalTime().EqualsExact(detail.UpdatedAt)).IsTrue();
        await Assert.That(detail.Notes.Select(note => note.Id)).IsEquivalentTo(new[] { "second", "first" }, CollectionOrdering.Matching);
        await Assert.That(detail.Notes[0].Body).IsEqualTo("First note body");
        await Assert.That(detail.Notes[0].Placement).IsNull();
        await Assert.That(detail.Notes[1].Placement!.Path).IsEqualTo("src/example.cs");
        await Assert.That(Later.AddMinutes(3).ToUniversalTime().EqualsExact(detail.Notes[1].CreatedAt)).IsTrue();
        await Assert.That(Later.AddMinutes(3).ToUniversalTime().EqualsExact(detail.Notes[1].UpdatedAt)).IsTrue();
        await Assert.That(detail.InitialRevision.RevisionId).IsEqualTo(initial.Reference.RevisionId.Value);
        await Assert.That(detail.InitialRevision.Digest).IsEqualTo(initial.Digest);
        await Assert.That(detail.CurrentRevision.RevisionId).IsEqualTo(current.Reference.RevisionId.Value);
        await Assert.That(detail.CurrentRevision.Digest).IsEqualTo(current.Digest);
        await Assert.That(detail.CurrentRevision.EvidenceSchemaVersion).IsEqualTo(current.SchemaVersion);
        EvidencePayload evidence = detail.CurrentRevision.OptionalEvidence;
        await Assert.That((evidence.CodeExcerpts!.Single()).Id).IsEqualTo("excerpt-1");
        await Assert.That(evidence.ChainOfEvents).IsEquivalentTo(new[] { new ChainOfEventsStepPayload("first", "excerpt-1"), new("then second") }, CollectionOrdering.Matching);
        await Assert.That(EvidencePayloadMapper.ToContent(evidence, detail.CurrentRevision.Title,
            detail.CurrentRevision.ShortDescription, detail.CurrentRevision.Severity)).IsEqualTo(current.Content);
        await Assert.That(Later.EqualsExact((evidence.ReproductionReport!.Verification!.Single()).RecordedAt!.Value)).IsTrue();

        await db.Database.ExecuteSqlRawAsync("UPDATE ContentRevisions SET ReportBytes = X'620D0A' WHERE RevisionId = 'r2'", Token);

        ReviewStorageException error = (await Assert.That(() => ReviewAdapters.FindingService(new ContextFactory(_directory)).GetAsync(finding.Id.Value, Token).AsTask()).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
    }

    [Test, Property("Requirement", "finding-write-recovery")]
    public async Task RegisterAsync_CancelledOrBusyWriterLeavesNoPartialRows()
    {
        // Arrange
        // Keep the real writer lock without waiting out the production timeout.
        SqliteFindingStorageService repository = await OpenAsync(_directory, reviewsTimeout: 1);
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);

        // Act
        Func<Task> act = () =>
            service.RegisterAsync(Request, new CancellationToken(true)).AsTask();

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();

        await using EpicDbContext db = Context(_directory);
        await db.Database.OpenConnectionAsync(Token);
        using SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        ReviewStorageException error = (await Assert.That(() => service.RegisterAsync(Request, Token).AsTask()).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        transaction.Rollback();

        await Assert.That(await service.QueryAsync(null, Token)).IsEmpty();
        await Assert.That(await CountAsync(db, "ContentRevisions")).IsEqualTo(0);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM FindingRegistrationReceipts").SingleAsync(Token)).IsEqualTo(0);
    }

    [Test, Property("Requirement", "finding-write-recovery")]
    public async Task RegisterAsync_CommitFailureReportsUncertainOutcomeAndAllowsReplay()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        await using EpicDbContext db = Context(_directory);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE commit_probe (revision_id TEXT REFERENCES Findings(FindingId) DEFERRABLE INITIALLY DEFERRED);
            CREATE TRIGGER fail_commit AFTER INSERT ON FindingRegistrationReceipts
            BEGIN
                INSERT INTO commit_probe VALUES ('absent');
            END;
            """, Token);

        // Act
        Func<Task> act = () => service.RegisterAsync(Request, Token).AsTask();

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        await Assert.That(await service.QueryAsync(null, Token)).IsEmpty();
        await Assert.That(await CountAsync(db, "ContentRevisions")).IsEqualTo(0);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM FindingRegistrationReceipts").SingleAsync(Token)).IsEqualTo(0);
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_commit", Token);

        Reviews.Contracts.Findings.FindingResponse registered = await service.RegisterAsync(Request, Token);
        await Assert.That(await service.RegisterAsync(Request, Token)).IsEqualTo(registered);
    }

    [Test, Property("Requirement", "finding-query-unicode")]
    [Arguments("Éclair", "éCLAIR", true)]
    [Arguments("Éclair", "eclair", false)]
    [Arguments("100%_done", "%_", true)]
    [Arguments("ordinary", "%", false)]
    public async Task QueryAsync_UsesOrdinalUnicodeCaseFoldingForTitleAndDescription(string value, string term, bool matches)
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        var service = new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System);
        Reviews.Contracts.Findings.FindingResponse title = await service.RegisterAsync(Request with { OperationKey = "title", Title = value }, Token);
        Reviews.Contracts.Findings.FindingResponse description = await service.RegisterAsync(Request with
        {
            OperationKey = "description",
            RevisionId = "description",
            Title = "Other",
            ShortDescription = value
        }, Token);
        IReadOnlyList<Reviews.Contracts.Findings.FindingResponse> results = await service.QueryAsync(" " + term + " ", Token);

        // Act
        string[] expected = matches ? [title.Id, description.Id] : [];

        // Assert
        await Assert.That(results.Select(result => result.Id)).IsEquivalentTo(expected, CollectionOrdering.Any);
    }

    [Test, Property("Requirement", "finding-query-bound")]
    public async Task QueryAsync_NewerMatchPrecedesTheEarlierFinding()
    {
        // Arrange
        SqliteFindingStorageService repository = await Sut;
        Reviews.Contracts.Findings.FindingResponse finding = await new FindingService(repository, ReviewAdapters.Catalog(new ContextFactory(_directory)), TimeProvider.System).RegisterAsync(Request, Token);
        await using EpicDbContext db = Context(_directory);
        string repositoryId = await RepositoryOfAsync(db, finding.Id);
        await ReviewTestData.RetainFindingAsync(repository, DomainFinding.CreateDirect(new("recent"),
            new("owner"), FindingRequestMapper.Admit(Request).Revision, Later), Guid.Parse(repositoryId), "recent", Token);
        // Act
        IReadOnlyList<Reviews.Contracts.Findings.FindingResponse> matches = await ReviewAdapters.FindingService(new ContextFactory(_directory)).QueryAsync(" first ", Token);

        // Assert
        await Assert.That(matches.Select(match => match.Id)).IsEquivalentTo(["recent", finding.Id], CollectionOrdering.Matching);
        await Assert.That(matches[0].RegisteredAt).IsEqualTo(Later.ToUniversalTime());
    }

    [Test, Property("Requirement", "database-schema-lineage")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InitializeAsync_UnrecognizedSchemaFailsWithRecoveryPathAndLeavesDataIntact(bool withHistory)
    {
        // Arrange
        await using EpicDbContext db = Context(_directory);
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

        // Act
        Func<Task> act = () =>
            EpicDatabaseMigrator.ApplyAsync(db.Database.GetDbConnection().DataSource, Token).AsTask();

        // Assert
        SqliteSchemaException error = (await Assert.That(act).ThrowsExactly<SqliteSchemaException>())!;

        await Assert.That(error.Message).Contains("Unsupported Epic database schema");
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT operation_key AS Value FROM findings").SingleAsync(Token)).IsEqualTo("original");
        await Assert.That(await db.Database.SqlQueryRaw<string>(
            "SELECT name AS Value FROM sqlite_schema WHERE name IN ('__EFMigrationsLock', 'Workspaces', 'Indexes')").ToListAsync(Token)).IsEmpty();
    }

    [Test, Property("Requirement", "flag-decision-provenance")]
    public async Task DbContext_RoundTripsDomainDismissalWithItsOperationReasonAndOffsets()
    {
        // Arrange
        await Sut;
        DateTimeOffset raisedAt = Later.AddHours(-1);
        var raised = Flag.Raise(new("dismissed"), new("owner"), FindingRequestMapper.Admit(Request).Revision, raisedAt, "raiser", ReviewTestData.Source);
        Flag dismissed = raised.Dismiss(new("dismiss-operation"), "reviewer", Later, "Retained reason");
        var factory = new ContextFactory(_directory);
        await ReviewTestData.RetainFlagAsync(ReviewAdapters.FlagStorage(factory), raised, FixtureIds.Repository, Token);
        await ReviewTestData.RetainDecisionAsync(ReviewAdapters.Decisions(factory), CatalogSeed.Workspace, dismissed, null, Token);

        // Act
        Flag retained = await ReviewTestData.LoadFlagAsync(ReviewAdapters.Decisions(factory), CatalogSeed.Workspace, dismissed.Id, Token);

        // Assert
        await Assert.That(retained.State).IsEqualTo(FlagState.Dismissed);
        await Assert.That(raisedAt.ToUniversalTime().EqualsExact(retained.RaisedAt)).IsTrue();
        await Assert.That(retained.Source).IsEqualTo(raised.Source);
        await Assert.That(retained.Decision).IsEqualTo(dismissed.Decision);
        await Assert.That(retained.Decision!.OperationKey.Value).IsEqualTo("dismiss-operation");
        await Assert.That(retained.Decision.Reason).IsEqualTo("Retained reason");
        await Assert.That(Later.ToUniversalTime().EqualsExact(retained.Decision.DecidedAt)).IsTrue();
        await Assert.That(dismissed.DraftContentRevision.HasSameContent(retained.DraftContentRevision)).IsTrue();
    }

    [Test, Property("Requirement", "labs-workspace-findings")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task WorkspaceReviewCatalog_CancelledAfterFullPage_SkipsContinuationQuery(bool flagsPage)
    {
        SqliteFindingStorageService storage = await Sut;
        var factory = new ContextFactory(_directory);
        if (flagsPage)
        {
            var flag = Flag.Raise(new("cancel-page"), new("owner"), FindingRequestMapper.Admit(Request).Revision,
                Later, "raiser", ReviewTestData.Source);
            await ReviewTestData.RetainFlagAsync(ReviewAdapters.FlagStorage(factory), flag, FixtureIds.Repository, Token);
        }
        else
        {
            await new FindingService(storage, ReviewAdapters.Catalog(factory), TimeProvider.System).RegisterAsync(Request, Token);
        }

        using var request = new CancellationTokenSource();
        var cancel = new CancelAfterReader(flagsPage ? "FROM \"Flags\"" : "FROM \"Findings\"", request);
        SqliteReviewQueryService query = ReviewAdapters.Query(new ContextFactory(_directory, cancel));

        Task<ReviewSnapshot> read = query.ReadAsync(new(CatalogSeed.Workspace, PageSize: 1), request.Token);

        await Assert.That(read.IsCanceled).IsTrue();
        OperationCanceledException error = (await Assert.That(() => read).Throws<OperationCanceledException>())!;
        await Assert.That(error.CancellationToken).IsEqualTo(request.Token);
        await Assert.That(cancel.Cancelled).IsTrue();
        await Assert.That(cancel.QueriesAfterCancellation).IsEqualTo(0);
    }

    [Test, Property("Requirement", "finding-revision-transition")]
    public async Task StagedFlagRevision_CancelledDuringLoad_SkipsInitialReadAndDoesNotReturnReplay()
    {
        await Sut;
        var factory = new ContextFactory(_directory);
        var id = new FlagId("cancel-revision");
        var initial = new ReviseFlag(id.Value, CatalogSeed.Workspace, RegisterFlag.InitialRevisionId(id), "Original", "Description", new());
        ReviseFlag next = initial with { RevisionId = "r2", Title = "Next" };
        var flag = Flag.Raise(id, new("owner"), initial.ToRevision("repo"), Later, "raiser", ReviewTestData.Source);
        await ReviewTestData.RetainFlagAsync(ReviewAdapters.FlagStorage(factory), flag, FixtureIds.Repository, Token);
        await ReviewAdapters.Flags(factory).ReviseAsync(next, Token);

        using var request = new CancellationTokenSource();
        var cancel = new CancelAfterReader("FROM \"FlagDisplayNumbers\"", request);
        var interrupted = new ContextFactory(_directory, cancel);
        Task<IFlagWriteTransaction> begin = ReviewAdapters.FlagStorage(interrupted).BeginAsync(id, request.Token);

        await Assert.That(begin.IsCanceled).IsTrue();
        await Assert.That(cancel.Cancelled).IsTrue();
        await Assert.That(cancel.QueriesAfterCancellation).IsEqualTo(0);

        using var duringInitialRead = new CancellationTokenSource();
        var cancelReplay = new CancelAfterReader("FROM \"ContentRevisions\"", duringInitialRead);
        FlagRegistrationService replay = ReviewAdapters.Flags(new ContextFactory(_directory, cancelReplay));
        await Assert.That(() => replay.ReviseAsync(next, duringInitialRead.Token)).Throws<OperationCanceledException>();
        await Assert.That(cancelReplay.Cancelled).IsTrue();
        await Assert.That((await ReviewAdapters.Flags(factory).ReviseAsync(next, Token)).RevisionId).IsEqualTo("r2");
    }

    [Test, Property("Requirement", "labs-workspace-findings")]
    public async Task WorkspaceReviewCatalog_ReadsOneSnapshotWhenAFlagIsAcceptedBetweenQueries()
    {
        // Arrange
        await Sut;
        var repositoryId = Guid.NewGuid().ToString("D");
        var workspaceId = Guid.NewGuid();
        var organizationId = Guid.NewGuid().ToString("D");
        ConcernContentRevision original = FindingRequestMapper.Admit(Request).Revision;
        var legacySeverity = Severity.FromRetained("major");
        var revision = new ConcernContentRevision(original.Reference, original.SchemaVersion,
            new(original.Content.Title, original.Content.ShortDescription, legacySeverity), original.GetReportBytes());
        var flag = Flag.Raise(new("concurrent-flag"), new("owner"), revision, Later.AddHours(-1), "raiser", ReviewTestData.Source);
        await using (EpicDbContext db = Context(_directory))
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode = WAL", Token);
            db.InsertWorkspace(workspaceId.ToString("D"), organizationId, "workspace", "Workspace");
            db.InsertRepository(repositoryId, organizationId, workspaceId.ToString("D"), "Local");
            db.InsertCheckout(repositoryId, workspaceId.ToString("D"), organizationId, "Repo", "REPO", null);
        }

        // Registration admits only current severities, so the historical label is retained through the storage port.
        await ReviewTestData.RetainFlagAsync(ReviewAdapters.FlagStorage(new ContextFactory(_directory)), flag, Guid.Parse(repositoryId), Token);

        var review = new FlagDecisionService(ReviewAdapters.Decisions(new ContextFactory(_directory)), new FixedClock(Later));
        var accept = new AcceptBeforeFlagsQuery(() => review.DecideAsync(
            new(workspaceId, flag.Id.Value, flag.DraftContentRevisionId.RevisionId.Value, FlagVerdict.Accepted, "decider"), Token)
            .GetAwaiter().GetResult().FindingId);
        SqliteReviewQueryService catalog = ReviewAdapters.Query(new ContextFactory(_directory, accept));

        // Act
        ReviewSnapshot before = await catalog.ReadAsync(new(workspaceId), Token);

        // Assert
        await Assert.That(accept.FindingId).IsNotNull();
        await Assert.That(before.Findings.Items).IsEmpty();
        FlagSummary raised = await Assert.That(before.Flags.Items).HasSingleItem();
        await Assert.That(raised.Status).IsEqualTo(FlagStatus.Raised);
        await Assert.That(raised.Revision.Severity).IsEqualTo(ReviewSeverity.Medium);
        await Assert.That(raised.Decision).IsNull();

        ReviewSnapshot after = await catalog.ReadAsync(new(workspaceId), Token);
        FindingSummary finding = await Assert.That(after.Findings.Items).HasSingleItem();
        await Assert.That(finding.Id).IsEqualTo(accept.FindingId);
        await Assert.That(finding.Revision.Severity).IsEqualTo(ReviewSeverity.Medium);
        await using EpicDbContext retained = Context(_directory);
        await Assert.That(await retained.Database.SqlQueryRaw<string>(
            "SELECT Severity || '|' || DigestSha256 AS Value FROM ContentRevisions").SingleAsync(Token)).IsEqualTo("major|" + revision.Digest);
        await Assert.That((after.Flags.Items.Single()).Decision!.FindingId).IsEqualTo(accept.FindingId);
        await Assert.That((after.Flags.Items.Single()).Status).IsEqualTo(FlagStatus.Accepted);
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
            await ReviewTestData.RetainDecisionAsync(new SqliteFlagDecisionStorageService(ReviewAdapters.UnitOfWork(databasePath), new ReviewsWorkspaceAssignments(catalog)),
                Guid.Parse(workspaceId), flag, finding, Token);
        }
    }

    private static async Task<SqliteFindingStorageService> OpenAsync(TemporaryDirectory directory, int? reviewsTimeout = null)
    {
        SqliteFindingStorageService repository = ReviewAdapters.Findings(new ContextFactory(directory, reviewsTimeout: reviewsTimeout));
        await Epic.Testing.TestDatabase.CreateAsync(Path.Combine(directory.Path, "reviews.db"), Token);
        await CatalogSeed.EnsureRepositoryAsync(Path.Combine(directory.Path, "reviews.db"), FixtureIds.Repository, cancellationToken: Token);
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

    private sealed class ContextFactory(TemporaryDirectory directory, IInterceptor? interceptor = null, int? reviewsTimeout = null) : IDbContextFactory<EpicDbContext>, IDbContextFactory<ReviewsDbContext>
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

    private sealed class AfterFirstFindingRead(Action compete) : DbCommandInterceptor
    {
        private bool _read;
        private bool _competed;

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            // The Finding row is in memory and its reader is closed; the competing writer commits before this writer saves.
            if (_read && !_competed)
            {
                _competed = true;
                compete();
            }

            _read |= command.CommandText.Contains("FROM \"Findings\"", StringComparison.Ordinal);
            return result;
        }
    }

    private sealed class AfterRevisionLookup(Action compete) : DbCommandInterceptor
    {
        private bool _competed;

        public override InterceptionResult DataReaderClosing(DbCommand command, DataReaderClosingEventData eventData,
            InterceptionResult result)
        {
            // This writer has looked the new revision up and did not find it; the competing writer commits before this writer saves.
            if (!_competed && command.CommandText.Contains("FROM \"ContentRevisions\"", StringComparison.Ordinal))
            {
                _competed = true;
                compete();
            }

            return result;
        }
    }

    private sealed class CancelAfterReader(string selection, CancellationTokenSource cancellation) : DbCommandInterceptor
    {
        internal bool Cancelled { get; private set; }
        internal int QueriesAfterCancellation { get; private set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            if (Cancelled)
            {
                QueriesAfterCancellation++;
            }

            return result;
        }

        public override InterceptionResult DataReaderClosing(DbCommand command, DataReaderClosingEventData eventData,
            InterceptionResult result)
        {
            if (!Cancelled && command.CommandText.Contains(selection, StringComparison.Ordinal))
            {
                Cancelled = true;
                cancellation.Cancel();
            }

            return result;
        }
    }

    private sealed class AcceptBeforeFlagsQuery(Func<string?> accept) : DbCommandInterceptor
    {
        private int _flagQueries;
        internal string? FindingId { get; private set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            // A concurrent acceptance between the two pages must not split their committed state.
            if (command.CommandText.Contains("FROM \"Flags\" AS", StringComparison.Ordinal) && ++_flagQueries == 1)
            {
                FindingId = accept();
            }

            return result;
        }
    }
}
