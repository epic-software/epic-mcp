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

namespace Epic.ContractTests;

[Property("Requirement", "labs-workspace-pull-requests")]
public sealed class RepositoryPullRequestPersistenceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly Source _source = new();
    private ReviewSession Sut => new(Path.Combine(_directory.Path, "epic.db"), new Origin(), _source);

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task Browse_IsReadOnlyAndReviewRetainsExactlyOneRequestAcrossRetriesAndRestart()
    {
        // Arrange
        var database = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database);
        (Guid workspaceId, string? id) = await RegisterAsync(database);
        SqlitePullRequestReviewStorageService store = CreateReviewStore(database);
        ReviewSession service = Sut;
        (Guid otherWorkspaceId, string? otherRepositoryId) = await RegisterAsync(database);

        // Act
        RepositoryPullRequestCatalog[] actual = await service.ListAsync(workspaceId, CancellationToken.None);

        // Assert
        RepositoryPullRequestCatalog catalog = await Assert.That(actual).HasSingleItem();
        await Assert.That(catalog.RepositoryId).IsEqualTo(Guid.Parse(id));
        await Assert.That(((await service.ListAsync(otherWorkspaceId, CancellationToken.None)).Single()).RepositoryId).IsEqualTo(Guid.Parse(otherRepositoryId));
        await Assert.That(() => service.ReviewAsync(otherWorkspaceId, id, Source.Pull(42).Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() => service.DetailAsync(otherWorkspaceId, id, Source.Pull(42).Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(catalog.PullRequests.Length).IsEqualTo(2);
        foreach (PullRequestSummary pull in catalog.PullRequests)
        {
            await Assert.That(pull.IsLocal).IsFalse();
        }
        await using (EpicDbContext db = EpicDbContextFactory.Create(database))
        {
            await Assert.That(await RetainedPullRequestsAsync(db)).IsEqualTo(0);
        }

        PullRequestSummary local = await service.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None);
        await Assert.That(local.IsLocal).IsTrue();
        await service.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None);
        await using (EpicDbContext db = EpicDbContextFactory.Create(database))
        {
            await Assert.That(await db.Database.SqlQueryRaw<string>(
                "SELECT Number || '|' || NativeRepositoryId || '|' || SourceRefName AS Value FROM PullRequests").SingleAsync()).IsEqualTo("42|native-repository|refs/heads/fix");
        }

        ReviewSession restarted = Sut;
        RepositoryPullRequestCatalog reloaded = await Assert.That(await restarted.ListAsync(workspaceId, CancellationToken.None)).HasSingleItem();
        await Assert.That(await restarted.ReviewsAsync(workspaceId)).Contains(review => review.RepositoryId == Guid.Parse(id) && review.Identity == Source.Pull(42).Identity);
        await Assert.That(reloaded.PullRequests.Single(x => x.Number == 7).IsLocal).IsFalse();
        JsonElement json = JsonSerializer.SerializeToElement(reloaded, JsonSerializerOptions.Web);
        foreach (JsonElement pull in json.GetProperty("pullRequests").EnumerateArray())
        {
            await Assert.That(pull.TryGetProperty("findings", out _)).IsFalse();
        }

        _source.Fail = true;
        RepositoryPullRequestCatalog failed = await Assert.That(await restarted.ListAsync(workspaceId, CancellationToken.None)).HasSingleItem();
        await Assert.That(failed.LoadError).IsNotNull();
        await Assert.That(failed.PullRequests).IsEmpty();
        await Assert.That(() => restarted.ReviewAsync(workspaceId, id, Source.Pull(7).Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await using EpicDbContext final = EpicDbContextFactory.Create(database);
        await Assert.That(await RetainedPullRequestsAsync(final)).IsEqualTo(1);
    }

    /// <summary>
    /// A caller-supplied policy survives Workspace registration and governs both retained PR reads.
    /// </summary>
    [Test]
    public async Task RetainedReviews_CustomAssignmentsHideRepositoryFromListAndDetail(CancellationToken cancellationToken)
    {
        string database = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database, cancellationToken);
        (Guid workspaceId, string repositoryId) = await RegisterAsync(database);
        PullRequestLocatorDto identity = Source.Pull(42).Identity;
        await Sut.ReviewAsync(workspaceId, repositoryId, identity, cancellationToken);
        await Assert.That(await Sut.ReviewsAsync(workspaceId)).HasSingleItem();

        var services = new ServiceCollection();
        var assignments = new NoAssignments();
        services.AddSingleton<IWorkspaceRepositoryAssignments>(assignments);
        services.AddReviewsPersistence(database);
        services.AddWorkspacePersistence(database);
        services.AddSingleton<IGitOriginQueryService>(new Origin());
        services.AddSingleton<IPullRequestQueryService>(_source);
        services.AddSingleton<IPullRequestReviewService, PullRequestReviews>();

        await using ServiceProvider provider = services.BuildServiceProvider();
        IPullRequestReviewService reviews = provider.GetRequiredService<IPullRequestReviewService>();

        await Assert.That(provider.GetRequiredService<IWorkspaceRepositoryAssignments>()).IsSameReferenceAs(assignments);
        await Assert.That(await reviews.ListAsync(workspaceId, cancellationToken)).IsEmpty();
        await Assert.That(() => reviews.DetailAsync(workspaceId, Guid.Parse(repositoryId), identity, cancellationToken))
            .ThrowsExactly<PullRequestAccessException>();
    }

    private sealed class NoAssignments : IWorkspaceRepositoryAssignments
    {
        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null,
            CancellationToken cancellationToken = default) => [];
    }

    [Test]
    public async Task FindingObservation_RequiresExplicitWorkspaceReview()
    {
        // Arrange
        var database = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database);

        (Guid workspaceId, string? id) = await RegisterAsync(database);
        var registrations = new ServiceCollection();
        registrations.AddReviewsPersistence(database);
        registrations.AddWorkspacePersistence(database);
        using ServiceProvider services = registrations.BuildServiceProvider();
        var findings = new FindingService(services.GetRequiredService<IFindingStorageService>(), services.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        FindingResponse finding = await findings.RegisterAsync(new("operation", "Title", "Description", "owner", "repo", "revision", 1,
            "High", "", Guid.Parse(id), PullRequest: PullRequestPayloadMapper.FromDomain(DomainPull(Source.Pull(42)))), CancellationToken.None);

        ReviewSession workspace = Sut;

        // Act
        RepositoryPullRequestCatalog[] actual = await workspace.ListAsync(workspaceId, CancellationToken.None);

        // Assert
        RepositoryPullRequestCatalog catalog = await Assert.That(actual).HasSingleItem();
        foreach (PullRequestSummary pull in catalog.PullRequests)
        {
            await Assert.That(pull.IsLocal).IsFalse();
        }
        await Assert.That(() => workspace.DetailAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();

        PullRequestSummary[] reviews = await Task.WhenAll(
            Task.Run(() => workspace.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None)),
            Task.Run(() => workspace.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None)));
        foreach (PullRequestSummary review in reviews)
        {
            await Assert.That(review.IsLocal).IsTrue();
        }

        ReviewSession restarted = Sut;
        RepositoryPullRequestCatalog reloaded = await Assert.That(await restarted.ListAsync(workspaceId, CancellationToken.None)).HasSingleItem();
        await Assert.That(await restarted.ReviewsAsync(workspaceId)).Contains(review => review.RepositoryId == Guid.Parse(id) && review.Identity == Source.Pull(42).Identity);
        await Assert.That((reloaded.PullRequests.Where(pull => pull.Number == 7).Single()).IsLocal).IsFalse();
        RepositoryPullRequestDetail detail = await restarted.DetailAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None);
        await Assert.That(detail.Details.Summary.IsLocal).IsTrue();
        JsonElement json = JsonSerializer.SerializeToElement(detail, JsonSerializerOptions.Web);
        await Assert.That(json.GetProperty("details").GetProperty("commentCount").GetInt32()).IsEqualTo(0);
        await Assert.That((await findings.GetAsync(finding.Id, CancellationToken.None))!.Detail!.PullRequest!.Number).IsEqualTo(42);
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        await Assert.That(await RetainedPullRequestsAsync(db)).IsEqualTo(1);
    }

    [Test]
    public async Task Review_KeepsRetainedIdentityAndRejectsSameNumberAtNewOriginUntilReviewed()
    {
        // Arrange
        var database = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database);
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        (Guid workspaceId, string? id) = await RegisterAsync(database);
        PullRequestSnapshotDto original = Source.Pull(42);

        var origin = new Origin();
        var service = new ReviewSession(database, origin, _source);

        // Act
        var actual = (await service.ReviewAsync(workspaceId, id, original.Identity, CancellationToken.None)).IsLocal;

        // Assert
        await Assert.That(actual).IsTrue();
        var originalId = await db.Database.SqlQueryRaw<string>("SELECT PullRequestId AS Value FROM WorkspacePullRequestReviews").SingleAsync();
        await Assert.That((await service.DetailAsync(workspaceId, id, original.Identity, CancellationToken.None)).Details.Summary.IsLocal).IsTrue();
        origin.Repository = "replacement";
        PullRequestSnapshotDto replacement = Source.Pull(42, "replacement");
        await Assert.That(() => service.ReviewAsync(workspaceId, id, replacement.Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        RegisterHosted(db, id, WorkspaceCatalogScope.OrganizationId.ToString("D"), "replacement", 1);
        PullRequestSnapshotDto opaque = Source.Pull(null, "replacement", "reviews/42");
        RepositoryPullRequestCatalog catalog = await Assert.That(await service.ListAsync(workspaceId, CancellationToken.None)).HasSingleItem();
        foreach (PullRequestSummary pull in catalog.PullRequests)
        {
            await Assert.That(pull.IsLocal).IsFalse();
        }
        await Assert.That(() => service.DetailAsync(workspaceId, id, original.Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() => service.ReviewAsync(workspaceId, id, original.Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();

        await Assert.That((await service.ReviewAsync(workspaceId, id, replacement.Identity, CancellationToken.None)).IsLocal).IsTrue();
        await Assert.That((await service.ReviewAsync(workspaceId, id, opaque.Identity, CancellationToken.None)).IsLocal).IsTrue();
        var restarted = new ReviewSession(database, origin, _source);
        await Assert.That((await restarted.DetailAsync(workspaceId, id, replacement.Identity, CancellationToken.None)).Details.Summary.Identity).IsEqualTo(replacement.Identity);
        await Assert.That((await restarted.DetailAsync(workspaceId, id, opaque.Identity, CancellationToken.None)).Details.Summary.Identity).IsEqualTo(opaque.Identity);
        await Assert.That(await RetainedPullRequestsAsync(db)).IsEqualTo(3);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM WorkspacePullRequestReviews").SingleAsync()).IsEqualTo(3);
        await Assert.That(await db.Database.SqlQuery<int>($"SELECT count(*) AS Value FROM WorkspacePullRequestReviews WHERE PullRequestId = {originalId}").SingleAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task VerifiedGitHubTransfer_KeepsTheSelectedReviewAndItsFindingLink(CancellationToken cancellationToken)
    {
        // Arrange
        string database = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database);
        (Guid workspace, string repository) = await RegisterAsync(database, registerHosted: false);
        var repositoryId = Guid.Parse(repository);
        var services = new ServiceCollection();
        services.AddReviewsPersistence(database);
        services.AddWorkspacePersistence(database);
        await using ServiceProvider host = services.BuildServiceProvider();
        Guid connection = host.GetRequiredService<IWorkspaceProviderConnections>()
            .Register(workspace, "GitHub", new Uri("https://github.com"), cancellationToken)!.Id;
        IWorkspaceHostedRemoteStore pins = host.GetRequiredService<IWorkspaceHostedRemoteStore>();
        var original = new ProviderRepositoryDto("github", "https://github.com/acme", "42");
        ProviderRepositoryDto moved = original with { Organization = "https://github.com/new-owner" };
        await Pin(original, "acme");
        var before = new ReviewSession(database, new Origin(), new Source { TargetOverride = original });
        var locator = new PullRequestLocatorDto(original, "number:42");
        await before.ReviewAsync(workspace, repository, locator, cancellationToken);
        var findings = new FindingService(host.GetRequiredService<IFindingStorageService>(),
            host.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        FindingResponse finding = await findings.RegisterAsync(new("transfer", "Title", "Description", "owner", "repo", "transfer-revision",
            1, "High", "", repositoryId, PullRequest: PullRequestPayloadMapper.FromDomain(DomainPull(Source.Pull(42) with { TargetRepository = original }))), cancellationToken);
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        string retainedId = await db.Database.SqlQueryRaw<string>("SELECT PullRequestId AS Value FROM WorkspacePullRequestReviews").SingleAsync(cancellationToken);
        var probe = new CommentProbe();
        var publisher = new FindingCommentService(host.GetRequiredService<IFindingPublicationTargetReader>(),
            host.GetRequiredService<IFindingCommentPublicationStorage>(), host.GetRequiredService<IWorkspaceCatalogQueryService>(),
            host.GetRequiredService<IWorkspaceRepositoryAssignments>(), new Origin(), probe, TimeProvider.System);
        var command = new PostFindingComment(workspace, finding.Id, "transfer-revision", Guid.NewGuid(), "Original comment");

        // Act
        FindingCommentReceipt posted = await publisher.PostAsync(command, cancellationToken);

        // Assert
        await Assert.That(posted.Comment!.PullRequest).IsEqualTo(locator);
        PostFindingComment uncertainCommand = command with { OperationKey = Guid.NewGuid(), Body = "Lost acknowledgement" };
        probe.LoseResponse = true;
        FindingCommentReceipt uncertain = await publisher.PostAsync(uncertainCommand, cancellationToken);
        await Assert.That(uncertain.Status).IsEqualTo(FindingCommentStatus.Uncertain);
        probe.LoseResponse = false;

        // A pre-upgrade uncertain claim did not store its destination in the receipt.
        string key = uncertainCommand.OperationKey.ToString("D");
        await Assert.That(await db.Database.ExecuteSqlAsync(
            $"UPDATE FindingCommentPublications SET ReceiptJson = json_remove(ReceiptJson, '$.ClaimTarget') WHERE OperationKey = {key}", cancellationToken)).IsEqualTo(1);

        await Pin(moved, "new-owner");
        await Assert.That(await db.Database.ExecuteSqlAsync($"""
            INSERT INTO RepositoryRemotes (RepositoryId, Ordinal, OrganizationId, CloneUrl, ConnectionId, RepositoryLocator, ProviderIdentity)
            SELECT RepositoryId, Ordinal + 1, OrganizationId, CloneUrl, ConnectionId, {"alias/repo"}, ProviderIdentity
            FROM RepositoryRemotes WHERE lower(RepositoryId) = lower({repository})
            """, cancellationToken)).IsEqualTo(1);
        FindingCommentReceipt fresh = await publisher.PostAsync(command with { OperationKey = Guid.NewGuid(), Body = "New owner" }, cancellationToken);
        await Assert.That(fresh.Comment!.PullRequest.Repository).IsEqualTo(moved);
        var after = new ReviewSession(database, new Origin(), new Source { TargetOverride = moved });
        PullRequestLocatorDto transferred = locator with { Repository = moved };
        await Assert.That(((await after.ReviewsAsync(workspace)).Single()).Identity).IsEqualTo(transferred);
        await Assert.That((await after.DetailAsync(workspace, repository, transferred, cancellationToken)).Details.Summary.IsLocal).IsTrue();
        await Assert.That((await after.ReviewAsync(workspace, repository, transferred, cancellationToken)).IsLocal).IsTrue();
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT PullRequestId AS Value FROM WorkspacePullRequestReviews").SingleAsync(cancellationToken)).IsEqualTo(retainedId);
        await Assert.That(await db.Database.SqlQuery<string>($"SELECT PullRequestId AS Value FROM Findings WHERE FindingId = {finding.Id}").SingleAsync(cancellationToken)).IsEqualTo(retainedId);
        await Assert.That(await db.Database.SqlQueryRaw<string>("SELECT ProviderOrganization AS Value FROM PullRequests").SingleAsync(cancellationToken)).IsEqualTo(moved.Organization);
        await Assert.That(await publisher.PostAsync(command, cancellationToken)).IsEqualTo(posted);
        await Assert.That(await publisher.PostAsync(uncertainCommand, cancellationToken)).IsEqualTo(uncertain);
        await Assert.That(() => publisher.PostAsync(command with { Body = "Different comment" }, cancellationToken)).ThrowsExactly<ReviewConflictException>();
        await Assert.That(probe.Destinations.Select(destination => destination.Repository)).IsEquivalentTo([original, original, moved], CollectionOrdering.Matching);

        async Task Pin(ProviderRepositoryDto repo, string owner)
        {
            HostedCheckoutSnapshot checkout = (await Assert.That(pins.ReadCheckout(workspace, repositoryId, cancellationToken)).IsTypeOf<HostedCheckoutSnapshot>())!;
            var observation = new HostedRemoteIdentity(repo, owner + "/repo", new Uri(repo.Organization + "/repo.git"));
            await Assert.That(pins.TryBind(workspace, repositoryId, checkout, connection, observation, cancellationToken)).IsEqualTo(HostedBindOutcome.Bound);
        }
    }

    [Test]
    public async Task Membership_ExcludesOtherOrganizationsAndRejectsUnregisteredImports()
    {
        // Arrange
        var database = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database);
        (Guid workspaceId, string? id) = await RegisterAsync(database, Guid.NewGuid());
        SqlitePullRequestReviewStorageService store = CreateReviewStore(database);

        // Act
        PullRequestReviewReference[] actual = await store.ListAsync(workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsEmpty();
        await Assert.That(() => store.SelectForReviewAsync(workspaceId, Guid.Parse(id), DomainPull(Source.Pull(42)), CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        await Assert.That(await RetainedPullRequestsAsync(db)).IsEqualTo(0);
    }

    [Test, Property("Requirement", "workspace-catalog-contracts")]
    public async Task ReviewAdmission_RechecksMembershipAfterAnEarlierCatalogRead()
    {
        // Arrange
        var database = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database);
        (Guid workspaceId, string? repositoryId) = await RegisterAsync(database);

        // Act
        IReadOnlyList<RepositoryCheckout> actual = new SqliteWorkspaceCatalogQueryService(database).ListRepositories(workspaceId);

        // Assert
        await Assert.That(actual).HasSingleItem();
        await using (EpicDbContext db = EpicDbContextFactory.Create(database))
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM WorkspaceRepositories WHERE RepositoryId = {repositoryId}");
        }
        PullRequestAccessException error = (await Assert.That(() => CreateReviewStore(database)
            .SelectForReviewAsync(workspaceId, Guid.Parse(repositoryId), DomainPull(Source.Pull(42)), CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.Message).IsEqualTo("The repository is no longer registered in this workspace.");
        await using EpicDbContext reopened = EpicDbContextFactory.Create(database);
        await Assert.That(await RetainedPullRequestsAsync(reopened)).IsEqualTo(0);
    }

    [Test]
    [Arguments("github", "https://github.com/team", "123")]
    [Arguments("ado", "https://dev.azure.com/example", "native-repository")]
    public async Task LocalCheckoutReview_ResolvesProviderTargetWithoutHostedRegistration(string provider, string organization, string nativeRepository)
    {
        // Arrange
        var database = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database);
        (Guid workspace, string repository) = await RegisterAsync(database, registerHosted: false);
        _source.TargetOverride = new(provider, organization, nativeRepository);
        ReviewSession service = Sut;

        // Act
        RepositoryPullRequestCatalog[] actual = await service.ListAsync(workspace, CancellationToken.None);

        // Assert
        RepositoryPullRequestCatalog catalog = await Assert.That(actual).HasSingleItem();
        PullRequestSummary selected = await Assert.That(catalog.PullRequests.Where(pull => pull.Number == 42)).HasSingleItem();

        await Assert.That(selected.IsLocal).IsFalse();
        await Assert.That((await service.ReviewAsync(workspace, repository, selected.Identity, CancellationToken.None)).IsLocal).IsTrue();
        await Assert.That((await service.ReviewAsync(workspace, repository, selected.Identity, CancellationToken.None)).IsLocal).IsTrue();

        ReviewSession restarted = Sut;
        RepositoryPullRequestDetail detail = await restarted.DetailAsync(workspace, repository, selected.Identity, CancellationToken.None);
        await Assert.That(detail.Details.Summary.Identity).IsEqualTo(selected.Identity);
        await Assert.That(detail.Details.Summary.IsLocal).IsTrue();
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        await Assert.That(await RetainedPullRequestsAsync(db)).IsEqualTo(1);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM WorkspacePullRequestReviews").SingleAsync()).IsEqualTo(1);
        await Assert.That(await db.Database.SqlQuery<int>($"SELECT Ordinal AS Value FROM RepositoryRemotes WHERE RepositoryId = {repository}").ToArrayAsync()).IsEmpty();
        await Assert.That(await db.Database.SqlQuery<string>($"SELECT ConnectionId AS Value FROM ProviderConnections").ToArrayAsync()).IsEmpty();
    }

    [Test]
    [Arguments("provider")]
    [Arguments("organization")]
    [Arguments("repository")]
    [Arguments("unresolved")]
    public async Task ReviewAdmission_RejectsUnrelatedOrUnresolvedHostedTargetsWithoutRetainingRows(string mismatch)
    {
        // Arrange
        var database = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database);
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

        SqlitePullRequestReviewStorageService store = CreateReviewStore(database);

        // Act
        Func<Task> act = () =>
            store.SelectForReviewAsync(workspace, Guid.Parse(repository), DomainPull(pull), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(await RetainedPullRequestsAsync(db)).IsEqualTo(0);
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM WorkspacePullRequestReviews").SingleAsync()).IsEqualTo(0);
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
        private readonly SqlitePullRequestReviewStorageService _store = CreateReviewStore(database);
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
        internal ProviderRepositoryDto? TargetOverride { get; set; }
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
    private static SqlitePullRequestReviewStorageService CreateReviewStore(string database)
    {
        var catalog = new SqliteWorkspaceCatalogQueryService(database);
        return new SqlitePullRequestReviewStorageService(ReviewAdapters.UnitOfWork(database), catalog, catalog);
    }
}
