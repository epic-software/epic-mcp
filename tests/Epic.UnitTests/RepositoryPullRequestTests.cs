using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using TUnit.Mocks.Arguments;

namespace Epic.UnitTests;

[Property("Requirement", "labs-workspace-pull-requests")]
public sealed class RepositoryPullRequestTests
{
    private readonly IWorkspaceRepositoryAssignmentsMock _catalog = IWorkspaceRepositoryAssignments.Mock();
    private readonly IGitOriginQueryServiceMock _origins = IGitOriginQueryService.Mock();
    private readonly IPullRequestQueryServiceMock _source = IPullRequestQueryService.Mock();
    private RepositoryPullRequests Sut => new(new ReviewsWorkspaceAssignments(() => WorkspaceAccess.Unrestricted, _catalog), _origins, _source);

    [Test]
    public async Task ListAsync_ProviderHasAnOpenPullRequest_ReturnsItsPreview(CancellationToken cancellationToken)
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var checkout = new RepositoryCheckout(workspace, "Team", Guid.NewGuid(), "Orders", "orders", "/orders");
        _catalog.ListRepositories(workspace, WorkspaceCatalogScope.OrganizationId, cancellationToken).Returns([checkout]);
        _origins.GetOriginAsync("/orders", cancellationToken).Returns("orders-origin");
        var observation = new PullRequestSnapshotDto(new("ado", "team", "orders"), 42, null, null, "topic", "main",
            "Review orders", "Active", false, "Author", null, null, null, DateTimeOffset.UnixEpoch);
        _source.ListActiveAsync("orders-origin", cancellationToken).Returns([new(observation, "Order validation")]);

        // Act
        RepositoryPullRequestCatalog[] repositories = await Sut.ListAsync(workspace, null, cancellationToken);

        // Assert
        RepositoryPullRequestCatalog repository = await Assert.That(repositories).HasSingleItem();
        PullRequestSummary pull = await Assert.That(repository.PullRequests).HasSingleItem();
        await Assert.That(pull.Number).IsEqualTo(42);
        await Assert.That(pull.Description).IsEqualTo("Order validation");
        await Assert.That(pull.IsLocal).IsFalse();
    }

    [Test]
    public async Task ListAsync_OneProviderFails_StillReturnsTheOtherRepository(CancellationToken cancellationToken)
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var orders = new RepositoryCheckout(workspace, "Team", Guid.NewGuid(), "Orders", "orders", "/orders");
        var billing = new RepositoryCheckout(workspace, "Team", Guid.NewGuid(), "Billing", "billing", "/billing");
        _catalog.ListRepositories(workspace, WorkspaceCatalogScope.OrganizationId, cancellationToken).Returns([orders, billing]);
        _origins.GetOriginAsync("/orders", cancellationToken).Throws(new PullRequestAccessException("Orders is unavailable"));
        _origins.GetOriginAsync("/billing", cancellationToken).Returns("billing-origin");
        _source.ListActiveAsync("billing-origin", cancellationToken).Returns([]);

        // Act
        RepositoryPullRequestCatalog[] repositories = await Sut.ListAsync(workspace, null, cancellationToken);

        // Assert
        await Assert.That(repositories.Single(repository => repository.RepositoryId == orders.RepositoryId).LoadError).IsEqualTo("Orders is unavailable");
        await Assert.That(repositories.Single(repository => repository.RepositoryId == billing.RepositoryId).LoadError).IsNull();
    }
}

[Property("Requirement", "labs-workspace-pull-requests")]
public sealed class PullRequestReviewTests
{
    private readonly IWorkspaceRepositoryAssignmentsMock _catalog = IWorkspaceRepositoryAssignments.Mock();
    private readonly IPullRequestReviewStorageServiceMock _store = IPullRequestReviewStorageService.Mock();
    private readonly IGitOriginQueryServiceMock _origins = IGitOriginQueryService.Mock();
    private readonly IPullRequestQueryServiceMock _source = IPullRequestQueryService.Mock();
    private PullRequestReviews Sut => new(new ReviewsWorkspaceAssignments(() => WorkspaceAccess.Unrestricted, _catalog), _store, _origins, _source);

    [Test]
    public async Task DetailAsync_UnregisteredRepository_RejectsTheRequest(CancellationToken cancellationToken)
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var repository = Guid.NewGuid();
        var identity = new PullRequestLocatorDto(new("ado", "team", "orders"), "number:42");
        _catalog.ListRepositories(workspace, WorkspaceCatalogScope.OrganizationId, cancellationToken).Returns([]);

        // Act
        Func<Task> read = () => Sut.DetailAsync(workspace, repository, identity, cancellationToken);

        // Assert
        await Assert.That(read).Throws<PullRequestAccessException>();
    }

    [Test]
    public async Task DetailAsync_PullRequestIsNotRetained_NamesTheButtonThatRetainsIt(CancellationToken cancellationToken)
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var checkout = new RepositoryCheckout(workspace, "Team", Guid.NewGuid(), "Orders", "orders", "/orders");
        var identity = new PullRequestLocatorDto(new("ado", "team", "orders"), "number:42");
        _catalog.ListRepositories(workspace, WorkspaceCatalogScope.OrganizationId, cancellationToken).Returns([checkout]);
        _store.IsRetainedAsync(workspace, checkout.RepositoryId, identity, cancellationToken).Returns(false);

        // Act
        Func<Task> read = () => Sut.DetailAsync(workspace, checkout.RepositoryId, identity, cancellationToken);

        // Assert
        PullRequestAccessException failure = (await Assert.That(read).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Message).IsEqualTo("Choose Start review on the Pull requests page before opening this pull request.");
    }

    [Test]
    public async Task DetailAsync_CatalogIsUnavailable_ReportsReviewStorageFailure(CancellationToken cancellationToken)
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var repository = Guid.NewGuid();
        var identity = new PullRequestLocatorDto(new("ado", "team", "orders"), "number:42");
        var catalogFailure = new WorkspaceStorageException(false);
        _catalog.ListRepositories(workspace, WorkspaceCatalogScope.OrganizationId, cancellationToken).Throws(catalogFailure);

        // Act
        Func<Task> read = () => Sut.DetailAsync(workspace, repository, identity, cancellationToken);

        // Assert
        ReviewStorageException failure = (await Assert.That(read).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(failure.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(failure.InnerException).IsSameReferenceAs(catalogFailure);
    }

    [Test]
    [Arguments("billing", null, PullRequestFailureKind.Unavailable)]
    [Arguments("orders", "/pull/42", PullRequestFailureKind.InvalidResponse)]
    public async Task ReviewAsync_ProviderReturnsUnusableDetails_LeavesTheReviewUnselected(
        string repository, string? url, PullRequestFailureKind expected, CancellationToken cancellationToken)
    {
        // Arrange
        var workspace = Guid.NewGuid();
        var checkout = new RepositoryCheckout(workspace, "Team", Guid.NewGuid(), "Orders", "orders", "/orders");
        var identity = new PullRequestLocatorDto(new("ado", "team", "orders"), "number:42");
        var observation = new PullRequestSnapshotDto(new("ado", "team", repository), 42, null, null, "topic", "main",
            "Review changes", "Active", false, "Author", null, null, url is null ? null : new Uri(url, UriKind.Relative), DateTimeOffset.UnixEpoch);
        _catalog.ListRepositories(workspace, WorkspaceCatalogScope.OrganizationId, cancellationToken).Returns([checkout]);
        _origins.GetOriginAsync("/orders", cancellationToken).Returns("orders-origin");
        _source.GetAsync("orders-origin", identity, cancellationToken).Returns(new PullRequestPreviewDto(observation, "Review changes"));

        // Act
        Func<Task> review = () => Sut.ReviewAsync(workspace, checkout.RepositoryId, identity, cancellationToken);

        // Assert
        PullRequestAccessException? failure = await Assert.That(review).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(failure!.Kind).IsEqualTo(expected);
        _store.SelectForReviewAsync(Arg.AnyArgs()).WasNeverCalled();
    }
}
