using Epic.Configuration;
using Epic.Providers.Contracts.Git;
using Epic.Providers.Contracts.PullRequests;
using Epic.Labs.Reviews.Contracts;
using System.Text.Json;
using Epic.Labs.Reviews.Domain.PullRequests;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Labs.Reviews;
using Epic.Labs.Reviews.Persistence;
using Epic.Labs.Workspace;
using Epic.Labs.Workspace.Persistence;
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
        var (workspaceId, id) = await RegisterAsync(database);
        var store = new RepositoryReviewStore(database);
        var source = new Source();
        var service = new ReviewSession(database, new Origin(), source);
        var (otherWorkspaceId, otherRepositoryId) = await RegisterAsync(database);
        var catalog = Assert.Single(await service.ListAsync(workspaceId, CancellationToken.None));
        Assert.Equal(id, catalog.RepositoryId);
        Assert.Equal(otherRepositoryId, Assert.Single(await service.ListAsync(otherWorkspaceId, CancellationToken.None)).RepositoryId);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(otherWorkspaceId, id, Source.Pull(42).Identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.DetailAsync(otherWorkspaceId, id, Source.Pull(42).Identity, CancellationToken.None));
        Assert.Equal(2, catalog.PullRequests.Length);
        Assert.All(catalog.PullRequests, pull => Assert.False(pull.IsLocal));
        await using (var db = EpicDbContextFactory.Create(database))
            Assert.Empty(await db.Set<PullRequest>().ToListAsync());

        var local = await service.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None);
        Assert.True(local.IsLocal);
        await service.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None);
        await using (var db = EpicDbContextFactory.Create(database))
        {
            var retained = Assert.Single(await db.Set<PullRequest>().ToListAsync());
            Assert.Equal(42, retained.Number);
            Assert.Equal("native-repository", retained.TargetRepository.NativeRepositoryId);
            Assert.Equal("refs/heads/fix", retained.SourceRefName);
        }

        var restarted = new ReviewSession(database, new Origin(), source);
        var reloaded = Assert.Single(await restarted.ListAsync(workspaceId, CancellationToken.None));
        Assert.Contains(await restarted.ReviewsAsync(workspaceId), review => review.RepositoryId == id && review.Identity == Source.Pull(42).Identity);
        Assert.False(reloaded.PullRequests.Single(x => x.Number == 7).IsLocal);
        var json = JsonSerializer.SerializeToElement(reloaded, JsonSerializerOptions.Web);
        Assert.All(json.GetProperty("pullRequests").EnumerateArray(), pull => Assert.False(pull.TryGetProperty("findings", out _)));

        source.Fail = true;
        var failed = Assert.Single(await restarted.ListAsync(workspaceId, CancellationToken.None));
        Assert.NotNull(failed.LoadError);
        Assert.Empty(failed.PullRequests);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => restarted.ReviewAsync(workspaceId, id, Source.Pull(7).Identity, CancellationToken.None));
        await using var final = EpicDbContextFactory.Create(database);
        Assert.Equal(1, await final.Set<PullRequest>().CountAsync());
    }

    [Fact]
    public async Task FindingObservation_RequiresExplicitWorkspaceReview()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);

        var (workspaceId, id) = await RegisterAsync(database);
        var registrations = new ServiceCollection();
        registrations.AddReviewsPersistence(database);
        using var services = registrations.BuildServiceProvider();
        var findings = new FindingService(services.GetRequiredService<IFindingRepository>());
        var finding = await findings.RegisterAsync(new("operation", "Title", "Description", "owner", "repo", "revision", 1,
            "High", "", Guid.Parse(id), PullRequest: PullRequestPayload.FromDomain(PullRequestMapping.ToDomain(Source.Pull(42)))), CancellationToken.None);

        var source = new Source();
        var workspace = new ReviewSession(database, new Origin(), source);
        var catalog = Assert.Single(await workspace.ListAsync(workspaceId, CancellationToken.None));
        Assert.All(catalog.PullRequests, pull => Assert.False(pull.IsLocal));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => workspace.DetailAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None));

        var reviews = await Task.WhenAll(
            Task.Run(() => workspace.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None)),
            Task.Run(() => workspace.ReviewAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None)));
        Assert.All(reviews, review => Assert.True(review.IsLocal));

        var restarted = new ReviewSession(database, new Origin(), source);
        var reloaded = Assert.Single(await restarted.ListAsync(workspaceId, CancellationToken.None));
        Assert.Contains(await restarted.ReviewsAsync(workspaceId), review => review.RepositoryId == id && review.Identity == Source.Pull(42).Identity);
        Assert.False(Assert.Single(reloaded.PullRequests, pull => pull.Number == 7).IsLocal);
        var detail = await restarted.DetailAsync(workspaceId, id, Source.Pull(42).Identity, CancellationToken.None);
        Assert.True(detail.Details.Summary.IsLocal);
        var json = JsonSerializer.SerializeToElement(detail, JsonSerializerOptions.Web);
        Assert.Equal(0, json.GetProperty("details").GetProperty("commentCount").GetInt32());
        Assert.Equal(42, (await findings.GetAsync(finding.Id, CancellationToken.None))!.Detail!.PullRequest!.Number);
        await using var db = EpicDbContextFactory.Create(database);
        Assert.Single(await db.Set<PullRequest>().ToListAsync());
    }

    [Fact]
    public async Task Migration_PreservesRetainedIdentityAndRejectsSameNumberAtNewOriginUntilReviewed()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await using var db = EpicDbContextFactory.Create(database);
        await db.GetService<IMigrator>().MigrateAsync("20261107081654_AddWorkspacePullRequestReviews");
        var (workspaceId, id) = await RegisterAsync(database);
        var original = Source.Pull(42);
        var originalId = Guid.NewGuid().ToString("D");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO PullRequests (PullRequestId, RepositoryId, ProviderPrKey, Provider, ProviderOrganization, NativeRepositoryId, Number, ObservedAtUtc)
            VALUES ({originalId}, {id}, {original.Reference}, {original.TargetRepository.Provider}, {original.TargetRepository.Organization},
                {original.TargetRepository.NativeRepositoryId}, {original.Number!.Value}, {original.ObservedAtUtc});
            INSERT INTO WorkspacePullRequestReviews (PullRequestId) VALUES ({originalId});
            """);

        await Assert.ThrowsAsync<EpicDatabaseSchemaException>(async () =>
            await EpicDatabaseMigrator.VerifyAsync(database, EpicDatabaseFeature.Index));
        await Assert.ThrowsAsync<EpicDatabaseSchemaException>(async () =>
            await EpicDatabaseMigrator.VerifyAsync(database, EpicDatabaseFeature.Workspace));
        await Assert.ThrowsAsync<EpicDatabaseSchemaException>(async () =>
            await EpicDatabaseMigrator.VerifyAsync(database, EpicDatabaseFeature.Reviews));
        await EpicDatabaseMigrator.ApplyAsync(database);
        await EpicDatabaseMigrator.VerifyAsync(database, EpicDatabaseFeature.Index);

        var origin = new Origin();
        var source = new Source();
        var service = new ReviewSession(database, origin, source);
        Assert.True((await service.DetailAsync(workspaceId, id, original.Identity, CancellationToken.None)).Details.Summary.IsLocal);
        origin.Repository = "replacement";
        var replacement = Source.Pull(42, "replacement");
        var opaque = Source.Pull(null, "replacement", "reviews/42");
        var catalog = Assert.Single(await service.ListAsync(workspaceId, CancellationToken.None));
        Assert.All(catalog.PullRequests, pull => Assert.False(pull.IsLocal));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.DetailAsync(workspaceId, id, original.Identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(workspaceId, id, original.Identity, CancellationToken.None));

        Assert.True((await service.ReviewAsync(workspaceId, id, replacement.Identity, CancellationToken.None)).IsLocal);
        Assert.True((await service.ReviewAsync(workspaceId, id, opaque.Identity, CancellationToken.None)).IsLocal);
        var restarted = new ReviewSession(database, origin, source);
        Assert.Equal(replacement.Identity, (await restarted.DetailAsync(workspaceId, id, replacement.Identity, CancellationToken.None)).Details.Summary.Identity);
        Assert.Equal(opaque.Identity, (await restarted.DetailAsync(workspaceId, id, opaque.Identity, CancellationToken.None)).Details.Summary.Identity);
        Assert.Equal(3, await db.Set<PullRequest>().CountAsync());
        Assert.Equal(3, await db.Set<WorkspacePullRequestReviewRow>().CountAsync());
        Assert.True(await db.Set<WorkspacePullRequestReviewRow>().AnyAsync(row => row.PullRequestId == originalId));
    }

    [Fact]
    public async Task Membership_ExcludesOtherOrganizationsAndRejectsUnregisteredImports()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        var (workspaceId, id) = await RegisterAsync(database, Guid.NewGuid());
        var store = new RepositoryReviewStore(database);
        Assert.Empty(await store.ListAsync(workspaceId, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => store.RetainAsync(workspaceId, id, PullRequestMapping.ToDomain(Source.Pull(42)), CancellationToken.None));
        await using var db = EpicDbContextFactory.Create(database);
        Assert.Empty(await db.Set<PullRequest>().ToListAsync());
    }

    [Fact, Trait("Requirement", "workspace-catalog-contracts")]
    public async Task ReviewAdmission_RechecksMembershipAfterAnEarlierCatalogRead()
    {
        using var directory = new TemporaryDirectory();
        var database = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        var (workspaceId, repositoryId) = await RegisterAsync(database);
        Assert.Single(new SqlWorkspaceCatalog(database).ListRepositories(workspaceId));
        await using (var db = EpicDbContextFactory.Create(database))
        {
            db.Remove(await db.Set<WorkspaceRepositoryRow>().SingleAsync(row => row.RepositoryId == repositoryId));
            await db.SaveChangesAsync();
        }
        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() => new RepositoryReviewStore(database)
            .RetainAsync(workspaceId, repositoryId, PullRequestMapping.ToDomain(Source.Pull(42)), CancellationToken.None));
        Assert.Equal("The repository is no longer registered in this workspace.", error.Message);
        await using var reopened = EpicDbContextFactory.Create(database);
        Assert.Empty(await reopened.Set<PullRequest>().ToArrayAsync());
    }

    private static async Task<(Guid WorkspaceId, string RepositoryId)> RegisterAsync(string database, Guid? organizationId = null)
    {
        var organization = (organizationId ?? InstallationDefaults.OrganizationId).ToString("D");
        var workspaceId = Guid.NewGuid();
        var workspace = workspaceId.ToString("D");
        var repository = Guid.NewGuid().ToString("D");
        await using var db = EpicDbContextFactory.Create(database);
        db.Add(new WorkspaceRow(workspace, organization, workspaceId.ToString("N")[..20], "Workspace"));
        db.Add(new RepositoryRow { RepositoryId = repository, OrganizationId = organization, Origin = "Local", ShortName = "repo" });
        db.Add(new WorkspaceRepositoryRow(repository, workspace, organization, "Repository", "REPOSITORY", "C:/repo"));
        await db.SaveChangesAsync();
        return (workspaceId, repository);
    }


    private sealed class ReviewSession(string database, IGitOriginQueryService origin, IPullRequestQueryService source)
    {
        private readonly RepositoryPullRequests browsing = new(new SqlWorkspaceCatalog(database), origin, source);
        private readonly RepositoryReviewStore store = new(database);
        public Task<RepositoryPullRequestCatalog[]> ListAsync(Guid workspaceId, CancellationToken token) => browsing.ListAsync(workspaceId, token);
        public Task<PullRequestReviewReference[]> ReviewsAsync(Guid workspaceId) => store.ListAsync(workspaceId, CancellationToken.None);
        public Task<PullRequestSummary> ReviewAsync(Guid workspaceId, string repositoryId, PullRequestLocatorDto identity, CancellationToken token) =>
            new PullRequestReviews(new SqlWorkspaceCatalog(database), store, origin, source).ReviewAsync(workspaceId, repositoryId, identity, token);
        public Task<RepositoryPullRequestDetail> DetailAsync(Guid workspaceId, string repositoryId, PullRequestLocatorDto identity, CancellationToken token) =>
            new PullRequestReviews(new SqlWorkspaceCatalog(database), store, origin, source).DetailAsync(workspaceId, repositoryId, identity, token);
    }

    private sealed class Origin : IGitOriginQueryService
    {
        internal string Repository { get; set; } = "native-repository";

        public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken) => Task.FromResult(Repository);
    }

    private sealed class Source : IPullRequestQueryService
    {
        internal bool Fail { get; set; }
        public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken) =>
            Fail ? throw new PullRequestAccessException("Provider unavailable.") : Task.FromResult<IReadOnlyList<PullRequestPreviewDto>>(Observations(origin).Select(pull => new PullRequestPreviewDto(pull, null)).ToArray());

        public Task<(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence)> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
            Task.FromResult((Find(origin, identity), new PullRequestEvidenceDto("Author", "fix", "main", null, "Succeeded", [], [], [], [], 0, 0, 0, null)));

        public Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
            Fail ? throw new PullRequestAccessException("Provider unavailable.") : Task.FromResult(new PullRequestPreviewDto(Find(origin, identity), null));

        private static PullRequestSnapshotDto Find(string origin, PullRequestLocatorDto identity) =>
            Observations(origin).Single(pull => pull.Reference == identity.Reference);

        private static PullRequestSnapshotDto[] Observations(string origin) => origin == "replacement"
            ? [Pull(42, origin), Pull(null, origin, "reviews/42")] : [Pull(42, origin), Pull(7, origin)];

        internal static PullRequestSnapshotDto Pull(int? number, string repository = "native-repository", string? externalReference = null) =>
            new(new("ado", "https://dev.azure.com/example", repository), number, externalReference, null,
            "refs/heads/fix", "refs/heads/main", "Fix " + number, "Active", false, "Author", null, null, null, DateTimeOffset.UtcNow);
    }
}
