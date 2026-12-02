using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index.Data.Sql;
using Epic.Infra.Git;
using Epic.Infra.Sqlite;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Findings;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "labs-workspace-pull-requests")]
public sealed class RepositoryPullRequestPersistenceTests
{
    [Fact]
    public async Task Browse_IsReadOnlyAndReviewRetainsExactlyOneRequestAcrossRetriesAndRestart()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        (Guid workspaceId, string? id) = await RegisterAsync(database);
        var store = new SqlitePullRequestReviewStorageService(ReviewAdapters.UnitOfWork(database), new SqliteWorkspaceCatalogQueryService(database));
        var source = new Source();
        var service = new ReviewSession(database, new Origin(), source);
        (Guid otherWorkspaceId, string? otherRepositoryId) = await RegisterAsync(database);
        RepositoryPullRequestCatalog catalog = Assert.Single(await service.ListAsync(workspaceId, CancellationToken.None));
        Assert.Equal(Guid.Parse(id), catalog.RepositoryId);
        Assert.Equal(Guid.Parse(otherRepositoryId), Assert.Single(await service.ListAsync(otherWorkspaceId, CancellationToken.None)).RepositoryId);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(otherWorkspaceId, id, Source.Pull(42).Identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.DetailAsync(otherWorkspaceId, id, Source.Pull(42).Identity, CancellationToken.None));
        Assert.Equal(2, catalog.PullRequests.Length);
        Assert.All(catalog.PullRequests, pull => Assert.False(pull.IsLocal));
        await using (EpicDbContext db = EpicDbContextFactory.Create(database))
        {
            Assert.Equal(0, await RetainedPullRequestsAsync(db));
        }

        PullRequestSummary local = await service.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None);
        Assert.True(local.IsLocal);
        await service.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None);
        await using (EpicDbContext db = EpicDbContextFactory.Create(database))
        {
            Assert.Equal("42|native-repository|refs/heads/fix", await db.Database.SqlQueryRaw<string>(
                "SELECT Number || '|' || NativeRepositoryId || '|' || SourceRefName AS Value FROM PullRequests").SingleAsync());
        }

        var restarted = new ReviewSession(database, new Origin(), source);
        RepositoryPullRequestCatalog reloaded = Assert.Single(await restarted.ListAsync(workspaceId, CancellationToken.None));
        Assert.Contains(await restarted.ReviewsAsync(workspaceId), review => review.RepositoryId == Guid.Parse(id) && review.Identity == Source.Pull(42).Identity);
        Assert.False(reloaded.PullRequests.Single(x => x.Number == 7).IsLocal);
        JsonElement json = JsonSerializer.SerializeToElement(reloaded, JsonSerializerOptions.Web);
        Assert.All(json.GetProperty("pullRequests").EnumerateArray(), pull => Assert.False(pull.TryGetProperty("findings", out _)));

        source.Fail = true;
        RepositoryPullRequestCatalog failed = Assert.Single(await restarted.ListAsync(workspaceId, CancellationToken.None));
        Assert.NotNull(failed.LoadError);
        Assert.Empty(failed.PullRequests);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => restarted.ReviewAsync(workspaceId, id, Source.Pull(7).Identity, CancellationToken.None));
        await using EpicDbContext final = EpicDbContextFactory.Create(database);
        Assert.Equal(1, await RetainedPullRequestsAsync(final));
    }

    [Fact]
    public async Task FindingObservation_RequiresExplicitWorkspaceReview()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);

        (Guid workspaceId, string? id) = await RegisterAsync(database);
        var registrations = new ServiceCollection();
        registrations.AddReviewsPersistence(database);
        registrations.AddWorkspacePersistence(database);
        using ServiceProvider services = registrations.BuildServiceProvider();
        var findings = new FindingService(services.GetRequiredService<IFindingStorageService>(), services.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        FindingResponse finding = await findings.RegisterAsync(new("operation", "Title", "Description", "owner", "repo", "revision", 1,
            "High", "", Guid.Parse(id), PullRequest: PullRequestPayloadMapper.FromDomain(DomainPull(Source.Pull(42)))), CancellationToken.None);

        var source = new Source();
        var workspace = new ReviewSession(database, new Origin(), source);
        RepositoryPullRequestCatalog catalog = Assert.Single(await workspace.ListAsync(workspaceId, CancellationToken.None));
        Assert.All(catalog.PullRequests, pull => Assert.False(pull.IsLocal));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => workspace.DetailAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None));

        PullRequestSummary[] reviews = await Task.WhenAll(
            Task.Run(() => workspace.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None)),
            Task.Run(() => workspace.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None)));
        Assert.All(reviews, review => Assert.True(review.IsLocal));

        var restarted = new ReviewSession(database, new Origin(), source);
        RepositoryPullRequestCatalog reloaded = Assert.Single(await restarted.ListAsync(workspaceId, CancellationToken.None));
        Assert.Contains(await restarted.ReviewsAsync(workspaceId), review => review.RepositoryId == Guid.Parse(id) && review.Identity == Source.Pull(42).Identity);
        Assert.False(Assert.Single(reloaded.PullRequests, pull => pull.Number == 7).IsLocal);
        RepositoryPullRequestDetail detail = await restarted.DetailAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None);
        Assert.True(detail.Details.Summary.IsLocal);
        JsonElement json = JsonSerializer.SerializeToElement(detail, JsonSerializerOptions.Web);
        Assert.Equal(0, json.GetProperty("details").GetProperty("commentCount").GetInt32());
        Assert.Equal(42, (await findings.GetAsync(finding.Id, CancellationToken.None))!.Detail!.PullRequest!.Number);
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        Assert.Equal(1, await RetainedPullRequestsAsync(db));
    }

    [Fact]
    public async Task Review_KeepsRetainedIdentityAndRejectsSameNumberAtNewOriginUntilReviewed()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        (Guid workspaceId, string? id) = await RegisterAsync(database);
        PullRequestSnapshotDto original = Source.Pull(42);

        var origin = new Origin();
        var source = new Source();
        var service = new ReviewSession(database, origin, source);
        Assert.True((await service.ReviewAsync(workspaceId, id, original.Identity, CancellationToken.None)).IsLocal);
        var originalId = await db.Database.SqlQueryRaw<string>("SELECT PullRequestId AS Value FROM WorkspacePullRequestReviews").SingleAsync();
        Assert.True((await service.DetailAsync(workspaceId, id, original.Identity, CancellationToken.None)).Details.Summary.IsLocal);
        origin.Repository = "replacement";
        PullRequestSnapshotDto replacement = Source.Pull(42, "replacement");
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(workspaceId, id, replacement.Identity, CancellationToken.None));
        RegisterHosted(db, id, WorkspaceCatalogScope.OrganizationId.ToString("D"), "replacement", 1);
        PullRequestSnapshotDto opaque = Source.Pull(null, "replacement", "reviews/42");
        RepositoryPullRequestCatalog catalog = Assert.Single(await service.ListAsync(workspaceId, CancellationToken.None));
        Assert.All(catalog.PullRequests, pull => Assert.False(pull.IsLocal));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.DetailAsync(workspaceId, id, original.Identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(workspaceId, id, original.Identity, CancellationToken.None));

        Assert.True((await service.ReviewAsync(workspaceId, id, replacement.Identity, CancellationToken.None)).IsLocal);
        Assert.True((await service.ReviewAsync(workspaceId, id, opaque.Identity, CancellationToken.None)).IsLocal);
        var restarted = new ReviewSession(database, origin, source);
        Assert.Equal(replacement.Identity, (await restarted.DetailAsync(workspaceId, id, replacement.Identity, CancellationToken.None)).Details.Summary.Identity);
        Assert.Equal(opaque.Identity, (await restarted.DetailAsync(workspaceId, id, opaque.Identity, CancellationToken.None)).Details.Summary.Identity);
        Assert.Equal(3, await RetainedPullRequestsAsync(db));
        Assert.Equal(3, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM WorkspacePullRequestReviews").SingleAsync());
        Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT count(*) AS Value FROM WorkspacePullRequestReviews WHERE PullRequestId = {originalId}").SingleAsync());
    }

    [Fact]
    public async Task VerifiedGitHubTransfer_KeepsTheSelectedReviewAndItsFindingLink()
    {
        using var directory = new TemporaryDirectory();
        string database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        (Guid workspace, string repository) = await RegisterAsync(database, registerHosted: false);
        var repositoryId = Guid.Parse(repository);
        var services = new ServiceCollection();
        services.AddReviewsPersistence(database);
        services.AddWorkspacePersistence(database);
        await using ServiceProvider host = services.BuildServiceProvider();
        CancellationToken token = TestContext.Current.CancellationToken;
        Guid connection = host.GetRequiredService<IWorkspaceProviderConnections>()
            .Register(workspace, "GitHub", new Uri("https://github.com"), token)!.Id;
        IWorkspaceHostedRemoteStore pins = host.GetRequiredService<IWorkspaceHostedRemoteStore>();
        var original = new ProviderRepositoryDto("github", "https://github.com/acme", "42");
        ProviderRepositoryDto moved = original with { Organization = "https://github.com/new-owner" };
        Pin(original, "acme");
        var before = new ReviewSession(database, new Origin(), new Source { TargetOverride = original });
        var locator = new PullRequestLocatorDto(original, "number:42");
        await before.ReviewAsync(workspace, repository, locator, token);
        var findings = new FindingService(host.GetRequiredService<IFindingStorageService>(),
            host.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        FindingResponse finding = await findings.RegisterAsync(new("transfer", "Title", "Description", "owner", "repo", "transfer-revision",
            1, "High", "", repositoryId, PullRequest: PullRequestPayloadMapper.FromDomain(DomainPull(Source.Pull(42) with { TargetRepository = original }))), token);
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        string retainedId = await db.Database.SqlQueryRaw<string>("SELECT PullRequestId AS Value FROM WorkspacePullRequestReviews").SingleAsync(token);
        var probe = new CommentProbe();
        var publisher = new FindingCommentService(host.GetRequiredService<IFindingPublicationTargetReader>(),
            host.GetRequiredService<IFindingCommentPublicationStorage>(), host.GetRequiredService<IWorkspaceCatalogQueryService>(),
            new Origin(), probe, TimeProvider.System);
        var command = new PostFindingComment(workspace, finding.Id, "transfer-revision", Guid.NewGuid(), "Original comment");
        FindingCommentReceipt posted = await publisher.PostAsync(command, token);
        Assert.Equal(locator, posted.Comment!.PullRequest);
        PostFindingComment uncertainCommand = command with { OperationKey = Guid.NewGuid(), Body = "Lost acknowledgement" };
        probe.LoseResponse = true;
        FindingCommentReceipt uncertain = await publisher.PostAsync(uncertainCommand, token);
        Assert.Equal(FindingCommentStatus.Uncertain, uncertain.Status);
        probe.LoseResponse = false;

        // A pre-upgrade uncertain claim did not store its destination in the receipt.
        string key = uncertainCommand.OperationKey.ToString("D");
        Assert.Equal(1, await db.Database.ExecuteSqlAsync(
            $"UPDATE FindingCommentPublications SET ReceiptJson = json_remove(ReceiptJson, '$.ClaimTarget') WHERE OperationKey = {key}", token));

        Pin(moved, "new-owner");
        Assert.Equal(1, await db.Database.ExecuteSqlAsync($"""
            INSERT INTO RepositoryRemotes (RepositoryId, Ordinal, OrganizationId, CloneUrl, ConnectionId, RepositoryLocator, ProviderIdentity)
            SELECT RepositoryId, Ordinal + 1, OrganizationId, CloneUrl, ConnectionId, {"alias/repo"}, ProviderIdentity
            FROM RepositoryRemotes WHERE lower(RepositoryId) = lower({repository})
            """, token));
        FindingCommentReceipt fresh = await publisher.PostAsync(command with { OperationKey = Guid.NewGuid(), Body = "New owner" }, token);
        Assert.Equal(moved, fresh.Comment!.PullRequest.Repository);
        var after = new ReviewSession(database, new Origin(), new Source { TargetOverride = moved });
        PullRequestLocatorDto transferred = locator with { Repository = moved };
        Assert.Equal(transferred, Assert.Single(await after.ReviewsAsync(workspace)).Identity);
        Assert.True((await after.DetailAsync(workspace, repository, transferred, token)).Details.Summary.IsLocal);
        Assert.True((await after.ReviewAsync(workspace, repository, transferred, token)).IsLocal);
        Assert.Equal(retainedId, await db.Database.SqlQueryRaw<string>("SELECT PullRequestId AS Value FROM WorkspacePullRequestReviews").SingleAsync(token));
        Assert.Equal(retainedId, await db.Database.SqlQuery<string>($"SELECT PullRequestId AS Value FROM Findings WHERE FindingId = {finding.Id}").SingleAsync(token));
        Assert.Equal(moved.Organization, await db.Database.SqlQueryRaw<string>("SELECT ProviderOrganization AS Value FROM PullRequests").SingleAsync(token));
        Assert.Equal(posted, await publisher.PostAsync(command, token));
        Assert.Equal(uncertain, await publisher.PostAsync(uncertainCommand, token));
        await Assert.ThrowsAsync<ReviewConflictException>(() => publisher.PostAsync(command with { Body = "Different comment" }, token));
        Assert.Equal([original, original, moved], probe.Destinations.Select(destination => destination.Repository));

        void Pin(ProviderRepositoryDto repo, string owner)
        {
            HostedCheckoutSnapshot checkout = Assert.IsType<HostedCheckoutSnapshot>(pins.ReadCheckout(workspace, repositoryId, token));
            var observation = new HostedRemoteIdentity(repo, owner + "/repo", new Uri(repo.Organization + "/repo.git"));
            Assert.Equal(HostedBindOutcome.Bound, pins.TryBind(workspace, repositoryId, checkout, connection, observation, token));
        }
    }

    [Fact]
    public async Task Membership_ExcludesOtherOrganizationsAndRejectsUnregisteredImports()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        (Guid workspaceId, string? id) = await RegisterAsync(database, Guid.NewGuid());
        var store = new SqlitePullRequestReviewStorageService(ReviewAdapters.UnitOfWork(database), new SqliteWorkspaceCatalogQueryService(database));
        Assert.Empty(await store.ListAsync(workspaceId, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => store.SelectForReviewAsync(workspaceId, Guid.Parse(id), DomainPull(Source.Pull(42)), CancellationToken.None));
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        Assert.Equal(0, await RetainedPullRequestsAsync(db));
    }

    [Fact, Trait("Requirement", "workspace-catalog-contracts")]
    public async Task ReviewAdmission_RechecksMembershipAfterAnEarlierCatalogRead()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        (Guid workspaceId, string? repositoryId) = await RegisterAsync(database);
        Assert.Single(new SqliteWorkspaceCatalogQueryService(database).ListRepositories(workspaceId));
        await using (EpicDbContext db = EpicDbContextFactory.Create(database))
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM WorkspaceRepositories WHERE RepositoryId = {repositoryId}");
        }
        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => new SqlitePullRequestReviewStorageService(ReviewAdapters.UnitOfWork(database), new SqliteWorkspaceCatalogQueryService(database))
            .SelectForReviewAsync(workspaceId, Guid.Parse(repositoryId), DomainPull(Source.Pull(42)), CancellationToken.None));
        Assert.Equal("The repository is no longer registered in this workspace.", error.Message);
        await using EpicDbContext reopened = EpicDbContextFactory.Create(database);
        Assert.Equal(0, await RetainedPullRequestsAsync(reopened));
    }

    [Theory]
    [InlineData("github", "https://github.com/team", "123")]
    [InlineData("ado", "https://dev.azure.com/example", "native-repository")]
    public async Task LocalCheckoutReview_ResolvesProviderTargetWithoutHostedRegistration(string provider, string organization, string nativeRepository)
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        (Guid workspace, string repository) = await RegisterAsync(database, registerHosted: false);
        var source = new Source { TargetOverride = new(provider, organization, nativeRepository) };
        var service = new ReviewSession(database, new Origin(), source);
        RepositoryPullRequestCatalog catalog = Assert.Single(await service.ListAsync(workspace, CancellationToken.None));
        PullRequestSummary selected = Assert.Single(catalog.PullRequests, pull => pull.Number == 42);

        Assert.False(selected.IsLocal);
        Assert.True((await service.ReviewAsync(workspace, repository, selected.Identity, CancellationToken.None)).IsLocal);
        Assert.True((await service.ReviewAsync(workspace, repository, selected.Identity, CancellationToken.None)).IsLocal);

        var restarted = new ReviewSession(database, new Origin(), source);
        RepositoryPullRequestDetail detail = await restarted.DetailAsync(workspace, repository, selected.Identity, CancellationToken.None);
        Assert.Equal(selected.Identity, detail.Details.Summary.Identity);
        Assert.True(detail.Details.Summary.IsLocal);
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        Assert.Equal(1, await RetainedPullRequestsAsync(db));
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM WorkspacePullRequestReviews").SingleAsync());
        Assert.Empty(await db.Database.SqlQuery<int>($"SELECT Ordinal AS Value FROM RepositoryRemotes WHERE RepositoryId = {repository}").ToArrayAsync());
        Assert.Empty(await db.Database.SqlQuery<string>($"SELECT ConnectionId AS Value FROM ProviderConnections").ToArrayAsync());
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("organization")]
    [InlineData("repository")]
    [InlineData("unresolved")]
    public async Task ReviewAdmission_RejectsUnrelatedOrUnresolvedHostedTargetsWithoutRetainingRows(string mismatch)
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        (Guid workspace, string? repository) = await RegisterAsync(database);
        ProviderRepositoryDto target = Source.Pull(42).TargetRepository;
        PullRequestSnapshotDto pull = Source.Pull(42) with
        {
            TargetRepository = new(mismatch == "provider" ? "github" : target.Provider,
                mismatch == "organization" ? "https://dev.azure.com/other" : target.Organization,
                mismatch == "repository" ? "other" : target.NativeRepositoryId)
        };
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        if (mismatch == "unresolved")
        {
            await db.Database.ExecuteSqlAsync($"UPDATE RepositoryRemotes SET ProviderIdentity = NULL WHERE RepositoryId = {repository}");
        }

        var store = new SqlitePullRequestReviewStorageService(ReviewAdapters.UnitOfWork(database), new SqliteWorkspaceCatalogQueryService(database));
        await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            store.SelectForReviewAsync(workspace, Guid.Parse(repository), DomainPull(pull), CancellationToken.None));
        Assert.Equal(0, await RetainedPullRequestsAsync(db));
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM WorkspacePullRequestReviews").SingleAsync());
    }

    private static PullRequest DomainPull(PullRequestSnapshotDto value) => new(
        new(value.TargetRepository.Provider, value.TargetRepository.Organization, value.TargetRepository.NativeRepositoryId),
        value.Number, value.ExternalReference,
        value.SourceRepository is { } source ? new(source.Provider, source.Organization, source.NativeRepositoryId) : null,
        value.SourceRefName, value.TargetRefName, value.Title, value.Status, value.IsDraft,
        value.CreatedBy, value.CreatedAtUtc, value.ClosedAtUtc, value.WebUrl, value.ObservedAtUtc);

    private static Task<int> RetainedPullRequestsAsync(EpicDbContext db) =>
        db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM PullRequests").SingleAsync();

    private static void RegisterHosted(EpicDbContext db, string repository, string organization, string nativeId, int ordinal)
    {
        var connection = db.Database.SqlQuery<string>($"SELECT ConnectionId AS Value FROM ProviderConnections WHERE OrganizationId = {organization}")
            .FirstOrDefault();
        if (connection is null)
        {
            connection = Guid.NewGuid().ToString("D");
            db.InsertProvider(connection, organization, "AzureDevOps", "https://dev.azure.com/example");
        }
        db.InsertRemote(repository, ordinal, organization, "https://dev.azure.com/example/project/_git/" + nativeId,
            connection, "project/" + nativeId, JsonSerializer.Serialize(new ProviderRepositoryDto("ado", "https://dev.azure.com/example", nativeId)));
    }

    private static async Task<(Guid WorkspaceId, string RepositoryId)> RegisterAsync(string database, Guid? organizationId = null, bool registerHosted = true)
    {
        var organization = (organizationId ?? WorkspaceCatalogScope.OrganizationId).ToString("D");
        var workspaceId = Guid.NewGuid();
        var workspace = workspaceId.ToString("D");
        var repository = Guid.NewGuid().ToString("D");
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        db.InsertWorkspace(workspace, organization, workspaceId.ToString("N")[..20], "Workspace");
        db.InsertRepository(repository, organization, "Local", "repo");
        db.InsertCheckout(repository, workspace, organization, "Repository", "REPOSITORY", "C:/repo");
        if (registerHosted)
        {
            RegisterHosted(db, repository, organization, "native-repository", 0);
        }
        return (workspaceId, repository);
    }


    private sealed class ReviewSession(string database, IGitOriginQueryService origin, IPullRequestQueryService source)
    {
        private readonly RepositoryPullRequests _browsing = new(new SqliteWorkspaceCatalogQueryService(database), origin, source);
        private readonly SqlitePullRequestReviewStorageService _store = new(ReviewAdapters.UnitOfWork(database), new SqliteWorkspaceCatalogQueryService(database));
        public Task<RepositoryPullRequestCatalog[]> ListAsync(Guid workspaceId, CancellationToken token) => _browsing.ListAsync(workspaceId, token);
        public Task<PullRequestReviewReference[]> ReviewsAsync(Guid workspaceId) => _store.ListAsync(workspaceId, CancellationToken.None);
        public Task<PullRequestSummary> ReviewAsync(Guid workspaceId, string repositoryId, PullRequestLocatorDto identity, CancellationToken token) =>
            new PullRequestReviews(new SqliteWorkspaceCatalogQueryService(database), _store, origin, source).ReviewAsync(workspaceId, Guid.Parse(repositoryId), identity, token);
        public Task<RepositoryPullRequestDetail> DetailAsync(Guid workspaceId, string repositoryId, PullRequestLocatorDto identity, CancellationToken token) =>
            new PullRequestReviews(new SqliteWorkspaceCatalogQueryService(database), _store, origin, source).DetailAsync(workspaceId, Guid.Parse(repositoryId), identity, token);
    }

    private sealed class Origin : IGitOriginQueryService
    {
        internal string Repository { get; set; } = "native-repository";

        public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken) => Task.FromResult(Repository);
    }

    private sealed class CommentProbe : IPullRequestCommentService
    {
        internal List<PullRequestLocatorDto> Destinations { get; } = [];
        internal bool LoseResponse { get; set; }

        public Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor,
            CancellationToken cancellationToken)
        {
            Destinations.Add(identity);
            return LoseResponse ? Task.FromException<CommentReferenceDto>(
                new PullRequestAccessException("Response lost.", PullRequestFailureKind.Unavailable) { WriteMayHaveCompleted = true })
                : Task.FromResult(new CommentReferenceDto(identity, CommentKind.General, "comment-42", "thread-42"));
        }

        public Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class Source : IPullRequestQueryService
    {
        internal bool Fail { get; set; }
        internal ProviderRepositoryDto? TargetOverride { get; init; }
        public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken) =>
            Fail ? throw new PullRequestAccessException("Provider unavailable.") : Task.FromResult<IReadOnlyList<PullRequestPreviewDto>>(Observations(origin).Select(pull => new PullRequestPreviewDto(pull, null)).ToArray());

        public Task<PullRequestDetailsDto> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
            Task.FromResult(new PullRequestDetailsDto(Find(origin, identity), new PullRequestEvidenceDto("Author", "fix", "main", null, "Succeeded", [], [], [], [], 0, 0, 0, null)));

        public Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
            Fail ? throw new PullRequestAccessException("Provider unavailable.") : Task.FromResult(new PullRequestPreviewDto(Find(origin, identity), null));

        private PullRequestSnapshotDto Find(string origin, PullRequestLocatorDto identity) =>
            Observations(origin).Single(pull => pull.Reference == identity.Reference);

        private PullRequestSnapshotDto[] Observations(string origin)
        {
            PullRequestSnapshotDto[] observations = origin == "replacement"
                ? [Pull(42, origin), Pull(null, origin, "reviews/42")] : [Pull(42, origin), Pull(7, origin)];
            return TargetOverride is { } target
                ? observations.Select(pull => pull with { TargetRepository = target }).ToArray()
                : observations;
        }

        internal static PullRequestSnapshotDto Pull(int? number, string repository = "native-repository", string? externalReference = null) =>
            new(new("ado", "https://dev.azure.com/example", repository), number, externalReference, null,
            "refs/heads/fix", "refs/heads/main", "Fix " + number, "Active", false, "Author", null, null, null, DateTimeOffset.UtcNow);
    }
}
