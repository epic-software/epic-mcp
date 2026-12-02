using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "labs-workspace-pull-requests")]
public sealed class RepositoryPullRequestTests
{
    private static readonly Guid s_repositoryId = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid s_workspaceId = Guid.NewGuid();
    [Fact]
    public async Task Browse_ListsExternalRequestsWithoutPersistingThemOrHidingRequestsAlreadyLocal()
    {
        var store = new Store();
        var source = new Source();
        var service = new RepositoryPullRequests(store, new Origin(), source);
        RepositoryPullRequestCatalog repository = Assert.Single(await service.ListAsync(s_workspaceId, CancellationToken.None));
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
        PullRequestSummary result = await new PullRequestReviews(store, store, new Origin(), source).ReviewAsync(s_workspaceId, s_repositoryId, Pull(42).Identity, CancellationToken.None);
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
        RepositoryPullRequestCatalog result = Assert.Single(await new RepositoryPullRequests(store, new Origin(), source).ListAsync(s_workspaceId, CancellationToken.None));
        Assert.Equal("Provider unavailable.", result.LoadError);
        Assert.Empty(result.PullRequests);
        Assert.Empty(store.Retained);
        source.Error = new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => new RepositoryPullRequests(store, new Origin(), source).ListAsync(s_workspaceId, CancellationToken.None));
    }

    [Fact]
    public async Task Review_RejectsUnknownCheckoutsAndFailedOrMismatchedProviderReads()
    {
        var store = new Store();
        var source = new Source();
        var service = new PullRequestReviews(store, store, new Origin(), source);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(s_workspaceId, Guid.NewGuid(), Pull(42).Identity, CancellationToken.None));
        Assert.Equal(0, source.ReadCount);
        source.ReturnWrongNumber = true;
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(s_workspaceId, s_repositoryId, Pull(42).Identity, CancellationToken.None));
        source.Error = new PullRequestAccessException("Access denied.");
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReviewAsync(s_workspaceId, s_repositoryId, Pull(42).Identity, CancellationToken.None));
        Assert.Empty(store.Retained);
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("organization")]
    [InlineData("repository")]
    public async Task Review_RejectsChangedProviderTargetBeforeRetainingLocalCheckout(string mismatch)
    {
        var store = new Store();
        PullRequestSnapshotDto selected = Pull(42);
        ProviderRepositoryDto target = selected.TargetRepository;
        var source = new Source
        {
            ObservationOverride = selected with
            {
                TargetRepository = new(mismatch == "provider" ? "github" : target.Provider,
                    mismatch == "organization" ? "https://dev.azure.com/other" : target.Organization,
                    mismatch == "repository" ? "other" : target.NativeRepositoryId)
            }
        };

        await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            new PullRequestReviews(store, store, new Origin(), source)
                .ReviewAsync(s_workspaceId, s_repositoryId, selected.Identity, CancellationToken.None));

        Assert.Equal(1, source.ReadCount);
        Assert.Empty(store.Retained);
    }

    [Fact]
    public async Task Detail_RequiresLocalMembershipAndNeverImportsAnExternalRequest()
    {
        var store = new Store();
        var source = new Source();
        var service = new PullRequestReviews(store, store, new Origin(), source);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.DetailAsync(s_workspaceId, s_repositoryId, Pull(42).Identity, CancellationToken.None));
        Assert.Equal(0, source.DetailCount);
        RepositoryPullRequestDetail detail = await service.DetailAsync(s_workspaceId, s_repositoryId, Pull(7).Identity, CancellationToken.None);
        Assert.Equal(7, detail.Details.Summary.Number);
        Assert.True(detail.Details.Summary.IsLocal);
        Assert.Equal("Fix 7", detail.Details.Summary.Title);
        Assert.Equal("Detail description", detail.Details.Summary.Description);
        Assert.Equal("/src/file.cs", Assert.Single(detail.Details.Changes).Path);
        Assert.Equal(4, detail.Details.CommentCount);
        Assert.Equal(1, source.DetailCount);
        Assert.Empty(store.Retained);
        Assert.Equal(2, store.MembershipChecks);
        Assert.Equal(0, store.Listings);
    }

    [Fact]
    public async Task Review_ValidatesProviderFactsBeforePersistingAndHonorsCancellationBeforeReading()
    {
        var store = new Store();
        PullRequestSnapshotDto observation = Pull(42) with { TargetRepository = new(" ", "team", "repo") };
        var source = new Source { ObservationOverride = observation };
        var service = new PullRequestReviews(store, store, new Origin(), source);
        PullRequestAccessException invalid = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            service.ReviewAsync(s_workspaceId, s_repositoryId, observation.Identity, CancellationToken.None));
        Assert.Equal(PullRequestFailureKind.InvalidResponse, invalid.Kind);
        Assert.IsAssignableFrom<ArgumentException>(invalid.InnerException);
        Assert.Empty(store.Retained);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var reads = source.ReadCount;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ReviewAsync(s_workspaceId, s_repositoryId, Pull(42).Identity, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.DetailAsync(s_workspaceId, s_repositoryId, Pull(7).Identity, cancellation.Token));
        Assert.Equal(reads, source.ReadCount);
        Assert.Equal(0, source.DetailCount);
    }

    private static PullRequestSnapshotDto Pull(int number) => new(new("ado", "https://dev.azure.com/example", "native"), number, null, null,
        "refs/heads/fix", "refs/heads/main", "Fix " + number, "Active", false, "Author", null, null, null, DateTimeOffset.UtcNow);

    private sealed class Store : IPullRequestReviewStorageService, IWorkspaceCatalogQueryService
    {
        internal List<PullRequest> Retained { get; } = [];
        internal int MembershipChecks { get; private set; }
        internal int Listings { get; private set; }
        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(s_workspaceId, workspaceId);
            Assert.Equal(WorkspaceCatalogScope.OrganizationId, organizationId);
            return [new(workspaceId, "Workspace", s_repositoryId, "Repository", "repo", "C:/repo")];
        }
        public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        Task<PullRequestReviewReference[]> IPullRequestReviewStorageService.ListAsync(Guid workspaceId, CancellationToken cancellationToken)
        {
            Listings++;
            return Task.FromResult<PullRequestReviewReference[]>([new(s_repositoryId, Pull(7).Identity)]);
        }

        public Task<bool> IsRetainedAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            MembershipChecks++;
            return Task.FromResult(repositoryId == s_repositoryId && identity == Pull(7).Identity);
        }

        public Task SelectForReviewAsync(Guid workspaceId, Guid repositoryId, PullRequest pull, CancellationToken cancellationToken)
        {
            Assert.Equal(s_repositoryId, repositoryId);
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
            if (Error is not null)
            {
                throw Error;
            }

            return Task.FromResult<IReadOnlyList<PullRequestPreviewDto>>([Preview(Pull(42)), Preview(Pull(7))]);
        }
        public Task<PullRequestDetailsDto> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin.Url, origin);
            DetailCount++;
            return Task.FromResult(new PullRequestDetailsDto(PullFor(identity), new PullRequestEvidenceDto(
                "Author", "fix", "main", "Detail description", "Succeeded", [], [new("/src/file.cs", "Edit", 1, 2, 3)], [], [], 0, 0, 4, null)));
        }
        private static PullRequestPreviewDto Preview(PullRequestSnapshotDto pull) => new(pull, pull.Number == 42 ? "Provider description" : null);

        private static PullRequestSnapshotDto PullFor(PullRequestLocatorDto identity) =>
            new[] { Pull(42), Pull(7) }.Single(pull => pull.Identity == identity);

        public Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            Assert.Equal(Origin.Url, origin);
            ReadCount++;
            if (Error is not null)
            {
                throw Error;
            }

            return Task.FromResult(Preview(ObservationOverride ?? (ReturnWrongNumber ? Pull(99) : PullFor(identity))));
        }
    }
}
