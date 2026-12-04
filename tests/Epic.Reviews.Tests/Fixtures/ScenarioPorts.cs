using System.Collections.Concurrent;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Tests;

/// <summary>
/// Supplies published membership facts without another module's database.
/// </summary>
internal sealed class ScenarioCatalog : IWorkspaceCatalogQueryService
{
    public WorkspaceAccess Access { get; set; } = WorkspaceAccess.Unrestricted;
    internal bool AssignRepository { get; set; } = true;

    internal ConcurrentQueue<(Guid WorkspaceId, Guid? OrganizationId, CancellationToken Token)> MembershipReads { get; } = new();
    private static readonly Guid s_organization = Guid.Parse("f93a21a4-948c-4871-b3be-ed1deee00004");

    public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return organizationId is null || organizationId == s_organization
            ? [new(ReviewsScenario.Workspace, s_organization, "REV", "Reviews"), new(ReviewsScenario.ForeignWorkspace, s_organization, "OTHER", "Other")]
            : [];
    }

    public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default) =>
        ListWorkspaces(cancellationToken: cancellationToken).SingleOrDefault(x => x.Id == workspaceId);

    public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MembershipReads.Enqueue((workspaceId, organizationId, cancellationToken));
        if (workspaceId != ReviewsScenario.Workspace && workspaceId != ReviewsScenario.ForeignWorkspace)
        {
            throw new InvalidOperationException("Unexpected workspace destination.");
        }

        return AssignRepository && workspaceId == ReviewsScenario.Workspace && (organizationId is null || organizationId == s_organization)
            ? [new(workspaceId, "Reviews", ReviewsScenario.Repository, "Repository", "REPO", null)] : [];
    }

    /// <summary>
    /// The hosted repositories of the scenario repository. Empty unless a case needs a provider identity.
    /// </summary>
    internal IReadOnlyList<HostedRepository> HostedRepositories { get; set; } = [];

    public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return repositoryId == ReviewsScenario.Repository ? new(repositoryId, HostedRepositories) : null;
    }
}

/// <summary>
/// Makes accidental provider traffic fail at the published boundary.
/// </summary>
internal sealed class ForbiddenReviewProviders : IGitOriginQueryService, IPullRequestQueryService, IPullRequestCommentService, IRepositoryIssueService
{
    private int _calls;
    internal int Calls => Volatile.Read(ref _calls);
    private Exception Unexpected(string boundary)
    {
        Interlocked.Increment(ref _calls);
        return new InvalidOperationException("Unexpected outbound call: " + boundary);
    }
    public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken) =>
        throw Unexpected("Git origin");

    public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken) =>
        throw Unexpected("pull request provider");

    public Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        throw Unexpected("pull request provider");

    public Task<PullRequestDetailsDto> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        throw Unexpected("pull request provider");

    public Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor, CancellationToken cancellationToken) =>
        throw Unexpected("comment publication");
    public Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken) =>
        throw Unexpected("comment reply");
    public Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken) =>
        throw Unexpected("comment edit");
    public Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken) =>
        throw Unexpected("comment deletion");

    public Task<IssueTargetDto> GetTargetAsync(string origin, ProviderRepositoryDto repository, CancellationToken cancellationToken) =>
        throw Unexpected("issue target");

    public Task<IssueReferenceDto> CreateAsync(string origin, ProviderRepositoryDto repository, RepositoryVisibility confirmedVisibility,
        IssueDraftDto draft, CancellationToken cancellationToken) =>
        throw Unexpected("issue creation");
}
