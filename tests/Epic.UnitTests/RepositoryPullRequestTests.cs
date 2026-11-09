using Epic.Contracts;
using Epic.Domain.Reviews.PullRequest;
using Epic.Labs.Workspace;
using Epic.Ports;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "labs-workspace-pull-requests")]
public sealed class RepositoryPullRequestTests
{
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
        Assert.True(repository.PullRequests[1].IsLocal);
        Assert.Null(repository.LoadError);
        Assert.Empty(store.Retained);
        Assert.Equal(0, source.ReadCount);
    }

    [Fact]
    public async Task Review_RereadsAndRetainsOnlyTheSelectedRequest()
    {
        var store = new Store();
        var source = new Source();
        var result = await new RepositoryPullRequests(store, new Origin(), source).ReviewAsync(WorkspaceId, "repo", Pull(42).Identity, CancellationToken.None);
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
        var service = new RepositoryPullRequests(store, new Origin(), source);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(WorkspaceId, "outside", Pull(42).Identity, CancellationToken.None));
        Assert.Equal(0, source.ReadCount);
        source.ReturnWrongNumber = true;
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(WorkspaceId, "repo", Pull(42).Identity, CancellationToken.None));
        source.Error = new PullRequestAccessException("Access denied.");
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(WorkspaceId, "repo", Pull(42).Identity, CancellationToken.None));
        Assert.Empty(store.Retained);
    }

    [Fact]
    public async Task Detail_RequiresLocalMembershipAndNeverImportsAnExternalRequest()
    {
        var store = new Store();
        var source = new Source();
        var service = new RepositoryPullRequests(store, new Origin(), source);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.DetailAsync(WorkspaceId, "repo", Pull(42).Identity, CancellationToken.None));
        Assert.Equal(0, source.DetailCount);
        var detail = await service.DetailAsync(WorkspaceId, "repo", Pull(7).Identity, CancellationToken.None);
        Assert.Equal(7, detail.Details.Summary.Number);
        Assert.True(detail.Details.Summary.IsLocal);
        Assert.Equal("Fix 7", detail.Details.Summary.Title);
        Assert.Equal("Detail description", detail.Details.Summary.Description);
        Assert.Equal("/src/file.cs", Assert.Single(detail.Details.Changes).Path);
        Assert.Equal(4, detail.Details.CommentCount);
        Assert.Equal(1, source.DetailCount);
        Assert.Empty(store.Retained);
    }

    private static PullRequest Pull(int number) => new(new("ado", "https://dev.azure.com/example", "native"), number, null, null,
        "refs/heads/fix", "refs/heads/main", "Fix " + number, "Active", false, "Author", null, null, null, DateTimeOffset.UtcNow);

    private sealed class Store : IRepositoryReviewStore
    {
        internal List<PullRequest> Retained { get; } = [];
        public Task<RepositoryReviewCheckout[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult<RepositoryReviewCheckout[]>([new("Workspace", "Repository", "repo", "C:/repo", "repo", [Pull(7).Identity])]);
        public Task RetainAsync(Guid workspaceId, string repositoryId, PullRequest pull, CancellationToken cancellationToken)
        {
            Assert.Equal("repo", repositoryId);
            Retained.Add(pull);
            return Task.CompletedTask;
        }
    }

    private sealed class Origin : ICheckoutOriginReader
    {
        internal const string Url = "https://dev.azure.com/example/Project/_git/Repository";

        public Task<string> ReadAsync(string? checkoutPath, CancellationToken cancellationToken)
        {
            Assert.Equal("C:/repo", checkoutPath);
            return Task.FromResult(Url);
        }
    }

    private sealed class Source : IRepositoryPullRequestSource
    {
        internal int ReadCount { get; private set; }
        internal int ListCount { get; private set; }
        internal int DetailCount { get; private set; }
        internal Exception? Error { get; set; }
        internal bool ReturnWrongNumber { get; set; }
        public Task<IReadOnlyList<PullRequestPreview>> ListAsync(string origin, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin.Url, origin);
            ListCount++;
            if (Error is not null) throw Error;
            return Task.FromResult<IReadOnlyList<PullRequestPreview>>([Preview(Pull(42)), Preview(Pull(7))]);
        }
        public Task<(PullRequest Observation, PullRequestEvidence Evidence)> ReadDetailAsync(string origin, PullRequestIdentity identity, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin.Url, origin);
            DetailCount++;
            return Task.FromResult((PullFor(identity), new PullRequestEvidence(
                "Author", "fix", "main", "Detail description", "Succeeded", [], [new("/src/file.cs", "Edit", 1, 2, 3)], [], [], 0, 0, 4, null)));
        }
        private static PullRequestPreview Preview(PullRequest pull) => new(pull, pull.Number == 42 ? "Provider description" : null);

        private static PullRequest PullFor(PullRequestIdentity identity) =>
            new[] { Pull(42), Pull(7) }.Single(pull => pull.Identity == identity);

        public Task<PullRequestPreview> ReadAsync(string origin, PullRequestIdentity identity, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin.Url, origin);
            ReadCount++;
            if (Error is not null) throw Error;
            return Task.FromResult(Preview(ReturnWrongNumber ? Pull(99) : PullFor(identity)));
        }
    }
}
