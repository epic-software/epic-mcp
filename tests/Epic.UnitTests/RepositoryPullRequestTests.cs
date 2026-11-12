using Epic.Configuration;
using Epic.Providers.Contracts.Git;
using Epic.Providers.Contracts.PullRequests;
using Epic.Labs.Reviews.Contracts;
using Epic.Labs.Workspace.Contracts;
using Epic.Labs.Reviews.Domain.PullRequests;
using Epic.Labs.Workspace;
using Epic.Labs.Reviews;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "labs-workspace-pull-requests")]
public sealed class RepositoryPullRequestTests
{
    private const string RepositoryId = "10000000-0000-0000-0000-000000000001";
    private static readonly Guid WorkspaceId = Guid.NewGuid();
    [Fact]
    public async Task Browse_ListsExternalRequestsWithoutPersistingThemOrHidingRequestsAlreadyLocal()
    {
        var store = new Store();
        var source = new Source();
        var service = new RepositoryPullRequests(store, new Origin(), source);
        var repository = Assert.Single(await service.ListAsync(WorkspaceId, CancellationToken.None));
        Assert.Equal(new long?[] { 42, 7 }, repository.PullRequests.Select(x => x.Number));
        Assert.Equal("Author", repository.PullRequests[0].CreatedBy);
        Assert.Equal("Provider description", repository.PullRequests[0].Description);
        Assert.Null(repository.PullRequests[1].Description);
        Assert.False(repository.PullRequests[0].IsLocal);
        Assert.False(repository.PullRequests[1].IsLocal);
        Assert.Null(repository.LoadError);
        Assert.Empty(store.Retained);
        Assert.Equal(0, source.ReadCount);
    }

    [Fact]
    public async Task Review_RereadsAndRetainsOnlyTheSelectedRequest()
    {
        var store = new Store();
        var source = new Source();
        var result = await new PullRequestReviews(store, store, new Origin(), source).ReviewAsync(WorkspaceId, RepositoryId, Pull(42).Identity, CancellationToken.None);
        Assert.True(result.IsLocal);
        Assert.Equal(42, result.Number);
        Assert.Equal("Author", result.CreatedBy);
        Assert.Equal("Provider description", result.Description);
        Assert.Equal(42, Assert.Single(store.Retained).Number);
        Assert.Equal(1, source.ReadCount);
        Assert.Equal(0, source.ListCount);
    }

    [Fact]
    public async Task Browse_KeepsProviderFailuresPerRepositoryAndPropagatesCancellation()
    {
        var store = new Store();
        var source = new Source { Error = new PullRequestAccessException("Provider unavailable.") };
        var result = Assert.Single(await new RepositoryPullRequests(store, new Origin(), source).ListAsync(WorkspaceId, CancellationToken.None));
        Assert.Equal("Provider unavailable.", result.LoadError);
        Assert.Empty(result.PullRequests);
        Assert.Empty(store.Retained);
        source.Error = new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => new RepositoryPullRequests(store, new Origin(), source).ListAsync(WorkspaceId, CancellationToken.None));
    }

    [Fact]
    public async Task Review_RejectsUnknownCheckoutsAndFailedOrMismatchedProviderReads()
    {
        var store = new Store();
        var source = new Source();
        var service = new PullRequestReviews(store, store, new Origin(), source);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(WorkspaceId, "outside", Pull(42).Identity, CancellationToken.None));
        Assert.Equal(0, source.ReadCount);
        source.ReturnWrongNumber = true;
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(WorkspaceId, RepositoryId, Pull(42).Identity, CancellationToken.None));
        source.Error = new PullRequestAccessException("Access denied.");
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(WorkspaceId, RepositoryId, Pull(42).Identity, CancellationToken.None));
        Assert.Empty(store.Retained);
    }

    [Fact]
    public async Task Detail_RequiresLocalMembershipAndNeverImportsAnExternalRequest()
    {
        var store = new Store();
        var source = new Source();
        var service = new PullRequestReviews(store, store, new Origin(), source);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.DetailAsync(WorkspaceId, RepositoryId, Pull(42).Identity, CancellationToken.None));
        Assert.Equal(0, source.DetailCount);
        var detail = await service.DetailAsync(WorkspaceId, RepositoryId, Pull(7).Identity, CancellationToken.None);
        Assert.Equal(7, detail.Details.Summary.Number);
        Assert.True(detail.Details.Summary.IsLocal);
        Assert.Equal("Fix 7", detail.Details.Summary.Title);
        Assert.Equal("Detail description", detail.Details.Summary.Description);
        Assert.Equal("/src/file.cs", Assert.Single(detail.Details.Changes).Path);
        Assert.Equal(4, detail.Details.CommentCount);
        Assert.Equal(1, source.DetailCount);
        Assert.Empty(store.Retained);
    }


    [Fact]
    public async Task Review_ValidatesProviderFactsBeforePersistingAndHonorsCancellationBeforeReading()
    {
        var store = new Store();
        var observation = Pull(42) with { TargetRepository = new(" ", "team", "repo") };
        var source = new Source { ObservationOverride = observation };
        var service = new PullRequestReviews(store, store, new Origin(), source);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ReviewAsync(WorkspaceId, RepositoryId, observation.Identity, CancellationToken.None));
        Assert.Empty(store.Retained);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var reads = source.ReadCount;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ReviewAsync(WorkspaceId, RepositoryId, Pull(42).Identity, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.DetailAsync(WorkspaceId, RepositoryId, Pull(7).Identity, cancellation.Token));
        Assert.Equal(reads, source.ReadCount);
        Assert.Equal(0, source.DetailCount);
    }

    private static PullRequestSnapshotDto Pull(int number) => new(new("ado", "https://dev.azure.com/example", "native"), number, null, null,
        "refs/heads/fix", "refs/heads/main", "Fix " + number, "Active", false, "Author", null, null, null, DateTimeOffset.UtcNow);

    private sealed class Store : IRepositoryReviewStore, IWorkspaceCatalog
    {
        internal List<PullRequest> Retained { get; } = [];
        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(WorkspaceId, workspaceId);
            Assert.Equal(InstallationDefaults.OrganizationId, organizationId);
            return [new(workspaceId, "Workspace", Guid.Parse(RepositoryId), "Repository", "repo", "C:/repo")];
        }
        public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        Task<PullRequestReviewReference[]> IRepositoryReviewStore.ListAsync(Guid workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult<PullRequestReviewReference[]>([new(RepositoryId, Pull(7).Identity)]);
        public Task RetainAsync(Guid workspaceId, string repositoryId, PullRequest pull, CancellationToken cancellationToken)
        {
            Assert.Equal(RepositoryId, repositoryId);
            Retained.Add(pull);
            return Task.CompletedTask;
        }
    }

    private sealed class Origin : IGitOriginQueryService
    {
        internal const string Url = "https://dev.azure.com/example/Project/_git/Repository";

        public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken)
        {
            Assert.Equal("C:/repo", checkoutPath);
            return Task.FromResult(Url);
        }
    }

    private sealed class Source : IPullRequestQueryService
    {
        internal int ReadCount { get; private set; }
        internal int ListCount { get; private set; }
        internal int DetailCount { get; private set; }
        internal Exception? Error { get; set; }
        internal PullRequestSnapshotDto? ObservationOverride { get; set; }
        internal bool ReturnWrongNumber { get; set; }
        public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin.Url, origin);
            ListCount++;
            if (Error is not null) throw Error;
            return Task.FromResult<IReadOnlyList<PullRequestPreviewDto>>([Preview(Pull(42)), Preview(Pull(7))]);
        }
        public Task<(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence)> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin.Url, origin);
            DetailCount++;
            return Task.FromResult((PullFor(identity), new PullRequestEvidenceDto(
                "Author", "fix", "main", "Detail description", "Succeeded", [], [new("/src/file.cs", "Edit", 1, 2, 3)], [], [], 0, 0, 4, null)));
        }
        private static PullRequestPreviewDto Preview(PullRequestSnapshotDto pull) => new(pull, pull.Number == 42 ? "Provider description" : null);

        private static PullRequestSnapshotDto PullFor(PullRequestLocatorDto identity) =>
            new[] { Pull(42), Pull(7) }.Single(pull => pull.Identity == identity);

        public Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin.Url, origin);
            ReadCount++;
            if (Error is not null) throw Error;
            return Task.FromResult(Preview(ObservationOverride ?? (ReturnWrongNumber ? Pull(99) : PullFor(identity))));
        }
    }
}
