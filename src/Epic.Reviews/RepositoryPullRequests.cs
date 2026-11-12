using Epic.Workspace.Contracts;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Browses provider facts without retaining pull requests as local reviews.
/// </summary>
internal sealed class RepositoryPullRequests(IWorkspaceCatalogQueryService catalog, IGitOriginQueryService origins, IPullRequestQueryService pullRequests)
{
    /// <summary>
    /// Keeps provider failures local to one repository while allowing cancellation to propagate.
    /// </summary>
    internal async Task<RepositoryPullRequestCatalog[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var result = new List<RepositoryPullRequestCatalog>();
        foreach (var checkout in catalog.ListRepositories(workspaceId, WorkspaceCatalogScope.OrganizationId, cancellationToken))
        {
            try
            {
                var origin = await origins.GetOriginAsync(checkout.CheckoutPath, cancellationToken);
                var pulls = await pullRequests.ListActiveAsync(origin, cancellationToken);
                result.Add(new(checkout.WorkspaceName, checkout.RepositoryName, checkout.ShortName,
                    checkout.CheckoutPath, checkout.RepositoryId, pulls.Select(preview =>
                    {
                        var pull = preview.Observation;
                        return new PullRequestSummary(pull.Identity, pull.Number, pull.ExternalReference, pull.Title,
                            pull.CreatedBy, preview.Description, pull.Status, pull.IsDraft,
                            pull.WebUrl?.AbsoluteUri, pull.ObservedAtUtc, false);
                    }).ToArray(), null));
            }
            catch (PullRequestAccessException error)
            {
                result.Add(new(checkout.WorkspaceName, checkout.RepositoryName, checkout.ShortName,
                    checkout.CheckoutPath, checkout.RepositoryId, [], error.Message));
            }
        }
        return result.ToArray();
    }
}
