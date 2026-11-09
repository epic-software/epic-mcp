using Epic.Ports;
using Epic.Domain.Reviews.PullRequest;

namespace Epic.Labs.Workspace;

/// <summary>
/// Keeps external browsing separate from retaining a selected review.
/// </summary>
internal sealed class RepositoryPullRequests(IRepositoryReviewStore store, ICheckoutOriginReader origins, IRepositoryPullRequestSource source)
{
    /// <summary>Reads provider metadata without admitting it to local storage.</summary>
    internal async Task<RepositoryPullRequestCatalog[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var result = new List<RepositoryPullRequestCatalog>();
        foreach (var checkout in await store.ListAsync(workspaceId, cancellationToken))
        {
            try
            {
                var origin = await origins.ReadAsync(checkout.CheckoutPath, cancellationToken);
                result.Add(Project(checkout, await source.ListAsync(origin, cancellationToken), null));
            }
            catch (PullRequestAccessException error) { result.Add(Project(checkout, [], error.Message)); }
        }
        return result.ToArray();
    }

    /// <summary>Rechecks the provider before retaining only the request chosen for review.</summary>
    internal async Task<RepositoryPullRequestSummary> ReviewAsync(Guid workspaceId, string repositoryId, PullRequestIdentity identity, CancellationToken cancellationToken)
    {
        var checkout = (await store.ListAsync(workspaceId, cancellationToken)).SingleOrDefault(x => x.RepositoryId == repositoryId)
            ?? throw new PullRequestAccessException("The repository is not registered in this workspace.");
        var origin = await origins.ReadAsync(checkout.CheckoutPath, cancellationToken);
        var preview = await source.ReadAsync(origin, identity, cancellationToken);
        var pull = preview.Observation;
        if (pull.Identity != identity) throw new PullRequestAccessException("The provider returned a different pull request.");
        await store.RetainAsync(workspaceId, repositoryId, pull, cancellationToken);
        return Summary(pull, preview.Description, true);
    }

    /// <summary>Requires a local review before reading its provider detail.</summary>
    internal async Task<RepositoryPullRequestDetail> DetailAsync(Guid workspaceId, string repositoryId, PullRequestIdentity identity, CancellationToken cancellationToken)
    {
        var checkout = (await store.ListAsync(workspaceId, cancellationToken)).SingleOrDefault(x => x.RepositoryId == repositoryId)
            ?? throw new PullRequestAccessException("The repository is not registered in this workspace.");
        if (!checkout.LocalReviews.Contains(identity))
            throw new PullRequestAccessException("Choose Review on the repository page before opening this pull request.");
        var origin = await origins.ReadAsync(checkout.CheckoutPath, cancellationToken);
        var (pull, evidence) = await source.ReadDetailAsync(origin, identity, cancellationToken);
        if (pull.Identity != identity) throw new PullRequestAccessException("The provider returned a different pull request.");
        var details = new PullRequestReviewDetails(Summary(pull, evidence.Description, true), evidence.CreatedBy, evidence.SourceBranch,
            evidence.TargetBranch, evidence.Description, evidence.MergeStatus, evidence.Commits, evidence.Changes,
            evidence.Reviewers, evidence.Policies, evidence.ActiveThreads, evidence.ResolvedThreads, evidence.CommentCount, evidence.RequiredApprovals);
        return new(repositoryId, checkout.RepositoryName, details);
    }

    private static RepositoryPullRequestCatalog Project(RepositoryReviewCheckout checkout, IReadOnlyList<PullRequestPreview> pulls, string? error) =>
        new(checkout.WorkspaceName, checkout.RepositoryName, checkout.ShortName, checkout.CheckoutPath, checkout.RepositoryId,
            pulls.Select(preview => Summary(preview.Observation, preview.Description, checkout.LocalReviews.Contains(preview.Observation.Identity))).ToArray(), error);

    private static RepositoryPullRequestSummary Summary(PullRequest pull, string? description, bool isLocal) =>
        new(pull.Identity, pull.Number, pull.ExternalReference, pull.Title, pull.CreatedBy, description,
            pull.Status, pull.IsDraft, pull.WebUrl?.AbsoluteUri, pull.ObservedAtUtc, isLocal);
}

/// <summary>Keeps the review use case independent of its storage provider.</summary>
internal interface IRepositoryReviewStore
{
    /// <summary>Reads membership and the exact provider requests already selected for review.</summary>
    Task<RepositoryReviewCheckout[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken);
    /// <summary>Commits the observation and its explicit review together under the registered repository.</summary>
    Task RetainAsync(Guid workspaceId, string repositoryId, PullRequest pull, CancellationToken cancellationToken);
}

/// <summary>Scopes external reads and local membership to a registered checkout.</summary>
internal sealed record RepositoryReviewCheckout(string WorkspaceName, string RepositoryName, string? ShortName,
    string? CheckoutPath, string RepositoryId, PullRequestIdentity[] LocalReviews);

/// <summary>Keeps unavailable lists distinct from empty repositories.</summary>
internal sealed record RepositoryPullRequestCatalog(string WorkspaceName, string RepositoryName, string? ShortName,
    string? CheckoutPath, string RepositoryId, RepositoryPullRequestSummary[] PullRequests, string? LoadError);

/// <summary>Projects external metadata and local membership without Finding data.</summary>
internal sealed record RepositoryPullRequestSummary(PullRequestIdentity Identity, long? Number, string? ExternalReference, string? Title,
    string? CreatedBy, string? Description, string? Status, bool? IsDraft, string? WebUrl, DateTimeOffset ObservedAtUtc, bool IsLocal);
